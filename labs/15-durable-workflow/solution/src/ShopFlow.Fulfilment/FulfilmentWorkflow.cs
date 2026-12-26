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
    private Decision? _decision;
    private string? _cancelled, _reason;

    [WorkflowQuery]
    public FulfilmentStatus Status => new(_stage, _decision?.By, _reason);

    [WorkflowRun]
    public virtual async Task<FulfilmentResult> RunAsync(FulfilmentOrder order)
    {
        try
        {
            // The undo is registered BEFORE the step: a step that "failed" may still have happened.
            _undo.Push(() => UndoAsync(a => a.ReleaseStockAsync(order.OrderId)));
            await Workflow.ExecuteActivityAsync((FulfilmentActivities a) => a.ReserveStockAsync(order.OrderId, order.Sku, order.Quantity), Quick);

            if (order.NeedsApproval) await WaitForApprovalAsync(order);
            await CheckFraudAsync(order);
            await WaitForBankHoursAsync(order);
            StopIfCancelled();

            _stage = Stage.Charging;
            _undo.Push(() => UndoAsync(a => a.RefundAsync(order.OrderId)));
            await Workflow.ExecuteActivityAsync((FulfilmentActivities a) => a.ChargeAsync(order.OrderId, order.DownPayment), Quick);
            StopIfCancelled();

            _stage = Stage.Shipping;
            _undo.Push(() => UndoAsync(a => a.CancelShipmentAsync(order.OrderId)));
            var tracking = await Workflow.ExecuteActivityAsync((FulfilmentActivities a) => a.BookShipmentAsync(order.OrderId),
                new() { StartToCloseTimeout = TimeSpan.FromSeconds(60), HeartbeatTimeout = order.Policy.CarrierHeartbeat, RetryPolicy = Quick.RetryPolicy });

            // From here on the parcel is on its way: a cancellation is too late.
            await Workflow.ExecuteActivityAsync((FulfilmentActivities a) => a.MailAsync(order.OrderId, "shipped"), Quick);
            _stage = Stage.Done;
            return new(tracking, null);
        }
        catch (Exception e) when (ReasonToStop(e) is { } reason)
        {
            (_stage, _reason) = (Stage.Undoing, reason);
            while (_undo.TryPop(out var undo)) await undo();
            await UndoAsync(a => a.MailAsync(order.OrderId, "refused"));
            _stage = Stage.Refused;
            if (TemporalException.IsCanceledException(e)) throw;   // Temporal should show "Canceled", not "Completed"
            return new(null, reason);
        }
    }

    // --- Messages -------------------------------------------------------------------------------------------------------------

    /// <summary>An update: the approver waits for the answer, and a refused update leaves no trace in the history.</summary>
    [WorkflowUpdate]
    public Task<FulfilmentStatus> DecideAsync(Decision decision)
    {
        _decision = decision;
        return Task.FromResult(Status);
    }

    [WorkflowUpdateValidator(nameof(DecideAsync))]
    public void ValidateDecide(Decision decision)
    {
        if (_stage != Stage.WaitingForApproval) throw new InvalidOperationException($"The order is not waiting for approval (stage {_stage}).");
        if (_decision is not null) throw new InvalidOperationException($"{_decision.By} has already decided.");
    }

    /// <summary>A signal: fire and forget. The process decides itself whether it is still in time.</summary>
    [WorkflowSignal]
    public Task CancelAsync(string reason)
    {
        _cancelled ??= reason;
        return Task.CompletedTask;
    }

    // --- Steps ----------------------------------------------------------------------------------------------------------------

    private async Task WaitForApprovalAsync(FulfilmentOrder order)
    {
        _stage = Stage.WaitingForApproval;
        var deadline = Workflow.UtcNow + order.Policy.Deadline;
        await Workflow.ExecuteActivityAsync((FulfilmentActivities a) => a.MailAsync(order.OrderId, "please-approve"), Quick);

        // A wait of three days is one timer row in the database of Temporal. No thread, no memory in this process.
        if (!await Workflow.WaitConditionAsync(Answered, order.Policy.RemindAfter))
        {
            await Workflow.ExecuteActivityAsync((FulfilmentActivities a) => a.MailAsync(order.OrderId, "reminder"), Quick);
            var left = deadline - Workflow.UtcNow;
            if (left <= TimeSpan.Zero || !await Workflow.WaitConditionAsync(Answered, left)) throw new OrderStopped("Nobody approved in time");
        }
        StopIfCancelled();
        if (!_decision!.Approved) throw new OrderStopped($"Refused by {_decision.By}");

        bool Answered() => _decision is not null || _cancelled is not null;
    }

    /// <summary>
    /// Added when orders were already waiting for approval. Patched() answers "no" while an order that passed this point with the
    /// old code is replayed, and "yes" (and writes a marker) for everybody else.
    /// </summary>
    protected virtual async Task CheckFraudAsync(FulfilmentOrder order)
    {
        if (!Workflow.Patched("fraud-check")) return;
        _stage = Stage.CheckingFraud;
        await Workflow.ExecuteActivityAsync((FulfilmentActivities a) => a.CheckFraudAsync(order.OrderId), Quick);
    }

    /// <summary>Workflow.UtcNow is the time stored in the history: a replay next week gets the same value again.</summary>
    protected virtual async Task WaitForBankHoursAsync(FulfilmentOrder order)
    {
        if (order.Policy.ChargeNotBefore is not { } opening || Workflow.UtcNow >= opening) return;
        _stage = Stage.WaitingForBank;
        await Workflow.DelayAsync(opening - Workflow.UtcNow);
    }

    /// <summary>CancellationToken.None: when the workflow itself is cancelled, the default token would cancel the clean-up as well.</summary>
    private static Task UndoAsync(System.Linq.Expressions.Expression<Func<FulfilmentActivities, Task>> activity) =>
        Workflow.ExecuteActivityAsync(activity, new() { StartToCloseTimeout = Quick.StartToCloseTimeout, RetryPolicy = Quick.RetryPolicy, CancellationToken = CancellationToken.None });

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
