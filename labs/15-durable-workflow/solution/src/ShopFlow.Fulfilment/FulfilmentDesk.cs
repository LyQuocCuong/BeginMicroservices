using Temporalio.Api.Enums.V1;
using Temporalio.Client;
using Temporalio.Exceptions;

namespace ShopFlow.Fulfilment;

/// <summary>What the rest of ShopFlow needs from the process. There is no table with orders in here: Temporal holds the state.</summary>
public sealed class FulfilmentDesk(ITemporalClient temporal, string taskQueue = FulfilmentWorkflow.TaskQueue)
{
    public static string IdOf(string orderId) => $"fulfilment-{orderId}";

    /// <summary>
    /// The workflow id is the idempotency key. Running: we get the running one. Finished: Temporal refuses a second one, for as long
    /// as it remembers the first (retention).
    /// </summary>
    public async Task StartAsync(FulfilmentOrder order)
    {
        try
        {
            await temporal.StartWorkflowAsync((FulfilmentWorkflow w) => w.RunAsync(order), new(IdOf(order.OrderId), taskQueue)
            {
                IdConflictPolicy = WorkflowIdConflictPolicy.UseExisting,
                IdReusePolicy = WorkflowIdReusePolicy.RejectDuplicate,
            });
        }
        catch (WorkflowAlreadyStartedException) { }   // done long ago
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
