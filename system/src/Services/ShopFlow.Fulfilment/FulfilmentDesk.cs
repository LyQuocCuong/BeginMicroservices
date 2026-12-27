using ShopFlow.ServiceDefaults.Telemetry;
using Temporalio.Api.Enums.V1;
using Temporalio.Client;
using Temporalio.Exceptions;

namespace ShopFlow.Fulfilment;

/// <summary>Temporal did not answer in time. The question may have arrived nevertheless, and all our questions can be repeated.</summary>
public sealed class TemporalAwayException(Exception cause) : Exception("Temporal does not answer", cause);

/// <summary>What the rest of the service needs from the process. There is no table with orders in here: Temporal holds the state.</summary>
public sealed class FulfilmentDesk(ITemporalClient temporal)
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(4);

    public static string IdOf(Guid orderId) => $"fulfilment-{orderId}";

    /// <summary>
    /// The workflow id is the idempotency key. Running: nothing happens. Finished: Temporal refuses a second one, for as long as it
    /// remembers the first (retention). After that a very late copy would wait for approval again, but Payment and Ordering still
    /// know the order: it can neither be charged twice nor cancelled after it was confirmed.
    /// </summary>
    public async Task StartAsync(InstallmentOrder order, CancellationToken ct)
    {
        ServiceTelemetry.ThisIsAbout(order.OrderId);
        try
        {
            await AskAsync(rpc => temporal.StartWorkflowAsync((FulfilmentWorkflow w) => w.RunAsync(order), new(IdOf(order.OrderId), FulfilmentWorkflow.TaskQueue)
            {
                IdConflictPolicy = WorkflowIdConflictPolicy.UseExisting,
                IdReusePolicy = WorkflowIdReusePolicy.RejectDuplicate,
                Rpc = rpc,
            }), ct);
        }
        catch (WorkflowAlreadyStartedException) { }   // done long ago
        catch (RpcException e) when (e.Code == RpcException.StatusCode.NotFound) { throw new TemporalAwayException(e); }   // the namespace is not there yet
    }

    /// <summary>Accepted: Problem is null. Refused: it says why. Both null: there is no such order in instalments.</summary>
    public async Task<(FulfilmentStatus? Status, string? Problem)> DecideAsync(Guid orderId, Decision decision, CancellationToken ct)
    {
        ServiceTelemetry.ThisIsAbout(orderId);
        try { return (await AskAsync(rpc => Handle(orderId).ExecuteUpdateAsync(w => w.DecideAsync(decision), new() { Rpc = rpc }), ct), null); }
        catch (WorkflowUpdateFailedException e) { return (null, e.InnerException?.Message ?? e.Message); }
        catch (RpcException e) when (e.Code == RpcException.StatusCode.NotFound)   // finished or unknown
        {
            return (null, await StatusAsync(orderId, ct) is { } finished ? $"The order is finished (stage {finished.Stage})." : null);
        }
    }

    /// <summary>Null: this order was not placed in instalments, or it ended so long ago that Temporal has deleted it.</summary>
    public async Task<FulfilmentStatus?> StatusAsync(Guid orderId, CancellationToken ct)
    {
        try { return await AskAsync(rpc => Handle(orderId).QueryAsync(w => w.Status, new() { Rpc = rpc }), ct); }
        catch (RpcException e) when (e.Code == RpcException.StatusCode.NotFound) { return null; }
    }

    private WorkflowHandle<FulfilmentWorkflow, FulfilmentStatus> Handle(Guid orderId) =>
        temporal.GetWorkflowHandle<FulfilmentWorkflow, FulfilmentStatus>(IdOf(orderId));

    /// <summary>Without a limit the client would go on trying by itself, while a person or a queue waits for the answer.</summary>
    private async Task<T> AskAsync<T>(Func<RpcOptions, Task<T>> question, CancellationToken ct)
    {
        try { await temporal.Connection.ConnectAsync().WaitAsync(Patience, ct); }   // only the first call really connects
        catch (Exception e) when (e is InvalidOperationException or TimeoutException) { throw new TemporalAwayException(e); }

        try { return await question(new() { Timeout = Patience, CancellationToken = ct }); }
        catch (Exception e) when (!ct.IsCancellationRequested && e is WorkflowUpdateRpcTimeoutOrCanceledException or RpcTimeoutOrCanceledException
            or RpcException { Code: RpcException.StatusCode.Unavailable or RpcException.StatusCode.DeadlineExceeded or RpcException.StatusCode.Cancelled })
        {
            throw new TemporalAwayException(e);
        }
    }
}
