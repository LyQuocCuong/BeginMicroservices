using Temporalio.Api.Enums.V1;
using Temporalio.Client;
using Temporalio.Exceptions;

namespace ShopFlow.Fulfilment;

/// <summary>What the rest of ShopFlow needs from the process. There is no table with orders in here: Temporal holds the state.</summary>
public sealed class FulfilmentDesk(ITemporalClient temporal, string taskQueue = FulfilmentWorkflow.TaskQueue)
{
    public static string IdOf(string orderId) => $"fulfilment-{orderId}";

    public async Task StartAsync(FulfilmentOrder order)
    {
        // TODO Lab 15 (7): the same order can arrive twice (Lab 04). A second start must do nothing, whether the first one is still
        //   running or finished long ago. Now it throws in the first case and ships a second parcel in the other one.
        //   Look at IdConflictPolicy and IdReusePolicy, and at the exception that comes back for an order that is finished.
        await temporal.StartWorkflowAsync((FulfilmentWorkflow w) => w.RunAsync(order), new(IdOf(order.OrderId), taskQueue));
    }

    /// <returns>Null: accepted. Otherwise the reason why not.</returns>
    public async Task<string?> DecideAsync(string orderId, Decision decision)
    {
        try { await Handle(orderId).ExecuteUpdateAsync(w => w.DecideAsync(decision)); return null; }
        catch (WorkflowUpdateFailedException e) { return e.InnerException?.Message ?? e.Message; }
        catch (RpcException e) when (e.Code == RpcException.StatusCode.NotFound) { return "The order is finished or unknown."; }
    }

    public Task CancelAsync(string orderId, string reason) => Handle(orderId).SignalAsync(w => w.CancelAsync(reason));
    public Task<FulfilmentStatus> StatusAsync(string orderId) => Handle(orderId).QueryAsync(w => w.Status);
    public Task<FulfilmentResult> ResultAsync(string orderId) => Handle(orderId).GetResultAsync();

    public WorkflowHandle<FulfilmentWorkflow, FulfilmentResult> Handle(string orderId) =>
        temporal.GetWorkflowHandle<FulfilmentWorkflow, FulfilmentResult>(IdOf(orderId));
}
