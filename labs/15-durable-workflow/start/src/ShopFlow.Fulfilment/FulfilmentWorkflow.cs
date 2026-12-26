using Temporalio.Exceptions;
using Temporalio.Workflows;

namespace ShopFlow.Fulfilment;

/// <summary>
/// The whole process, top to bottom, as if nothing could ever crash. After a crash Temporal runs this method again from the first
/// line and feeds it the recorded results, so it must take the same decisions every time: no clock, no random, no I/O in here.
/// Not sealed, and two steps are virtual: ShopFlow.Drill derives other versions of the process from it.
/// </summary>
[Workflow("Fulfilment")]
public class FulfilmentWorkflow
{
    public const string TaskQueue = "fulfilment";

    /// <summary>No limit on the attempts: Payment being down for an hour is not a reason to lose an order.</summary>
    private static readonly ActivityOptions Quick = new()
    {
        StartToCloseTimeout = TimeSpan.FromSeconds(10),
        RetryPolicy = new() { InitialInterval = TimeSpan.FromMilliseconds(200), BackoffCoefficient = 2, MaximumInterval = TimeSpan.FromSeconds(30) },
    };

    private readonly Stack<Func<Task>> _undo = new();
    private Stage _stage = Stage.Reserving;
    private Decision? _decision = null;
    private string? _cancelled = null, _reason = null;

    [WorkflowQuery]
    public FulfilmentStatus Status => new(_stage, _decision?.By, _reason);

    [WorkflowRun]
    public virtual async Task<FulfilmentResult> RunAsync(FulfilmentOrder order)
    {
        // TODO Lab 15 (3): the process. Set _stage before each step.
        //   1. ReserveStock -> WaitForApprovalAsync (only if order.NeedsApproval) -> CheckFraudAsync -> WaitForBankHoursAsync
        //      -> Charge -> BookShipment -> mail "shipped" -> Stage.Done
        //   2. push the undo of a step on _undo BEFORE the step runs: a step that "failed" may still have happened
        //   3. StopIfCancelled() before the money and before the parcel
        //   4. catch (Exception e) when (ReasonToStop(e) is { } reason): run every undo, last one first, then mail "refused" and
        //      return the reason. Was the workflow itself cancelled (TemporalException.IsCanceledException)? Then throw again at the end.
        //   BookShipment gets its own ActivityOptions: 60 s StartToCloseTimeout, HeartbeatTimeout from order.Policy.CarrierHeartbeat.
        await Workflow.ExecuteActivityAsync((FulfilmentActivities a) => a.ReserveStockAsync(order.OrderId, order.Sku, order.Quantity), Quick);
        throw new ApplicationFailureException("TODO Lab 15 (3)", nonRetryable: true);
    }

    // --- Messages -------------------------------------------------------------------------------------------------------------

    // TODO Lab 15 (4a): remember the decision and return the Status. The approver waits for this answer.
    [WorkflowUpdate]
    public Task<FulfilmentStatus> DecideAsync(Decision decision) => Task.FromResult(Status);

    // TODO Lab 15 (4b): throw when the order is not in Stage.WaitingForApproval, or when somebody has already decided.
    [WorkflowUpdateValidator(nameof(DecideAsync))]
    public void ValidateDecide(Decision decision) { }

    // TODO Lab 15 (4c): remember the reason in _cancelled. Fire and forget: the process itself looks at it when it is in time.
    [WorkflowSignal]
    public Task CancelAsync(string reason) => Task.CompletedTask;

    // --- Steps ----------------------------------------------------------------------------------------------------------------

    private async Task WaitForApprovalAsync(FulfilmentOrder order)
    {
        // TODO Lab 15 (4d): mail "please-approve", then wait for _decision or _cancelled with Workflow.WaitConditionAsync.
        //   After order.Policy.RemindAfter without an answer: mail "reminder", and wait again until order.Policy.Deadline has passed
        //   since the start of the waiting. No answer, a "no" or a cancellation: throw new OrderStopped(reason) with
        //   "Nobody approved in time" / "Refused by {name}" / StopIfCancelled().
        await Task.CompletedTask;
        throw new ApplicationFailureException("TODO Lab 15 (4)", nonRetryable: true);
    }

    /// <summary>A new step. Orders of the previous release are already waiting further down.</summary>
    protected virtual async Task CheckFraudAsync(FulfilmentOrder order)
    {
        // TODO Lab 15 (6): call the activity CheckFraudAsync (Stage.CheckingFraud), but only for orders that did not pass this point with
        //   the old release: Workflow.Patched("fraud-check"). Run T6_PatchTests first without Patched() and read the error.
        await Task.CompletedTask;
    }

    // TODO Lab 15 (5): this works on every developer machine and breaks at the first deploy. Why? Replace the forbidden calls.
    protected virtual async Task WaitForBankHoursAsync(FulfilmentOrder order)
    {
        if (order.Policy.ChargeNotBefore is not { } opening || DateTimeOffset.UtcNow >= opening) return;
        _stage = Stage.WaitingForBank;
        await Workflow.DelayAsync(opening - DateTimeOffset.UtcNow);
    }

    // TODO Lab 15 (3b): when the workflow itself is cancelled, the default token cancels these activities as well. Give them another one.
    private static Task UndoAsync(System.Linq.Expressions.Expression<Func<FulfilmentActivities, Task>> activity) =>
        Workflow.ExecuteActivityAsync(activity, new() { StartToCloseTimeout = Quick.StartToCloseTimeout, RetryPolicy = Quick.RetryPolicy });

    private void StopIfCancelled() { if (_cancelled is not null) throw new OrderStopped($"Cancelled: {_cancelled}"); }

    private sealed class OrderStopped(string reason) : Exception(reason);

    /// <summary>Null for everything we did not foresee: a bug must not refund money. Temporal then retries until the bug is fixed.</summary>
    private static string? ReasonToStop(Exception e) => e switch
    {
        OrderStopped => e.Message,
        ActivityFailureException { InnerException: ApplicationFailureException { ErrorType: "Refused" } refused } => refused.Message,
        _ when TemporalException.IsCanceledException(e) => "Stopped by an operator",
        _ => null,
    };
}
