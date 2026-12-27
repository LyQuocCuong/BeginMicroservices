using System.Text.Json.Serialization;
using Temporalio.Exceptions;
using Temporalio.Workflows;

namespace ShopFlow.Fulfilment;

/// <summary>Part of the INPUT, not read from the configuration later: an order that already waits keeps the rules it started with.</summary>
public sealed record ApprovalPolicy(TimeSpan RemindAfter, TimeSpan Deadline);

/// <summary>Everything in here is stored in the history of the workflow and visible in its web UI. No customer, no name.</summary>
public sealed record InstallmentOrder(Guid OrderId, decimal DownPayment, ApprovalPolicy Policy);

/// <param name="By">The id of the person in the token, not a name.</param>
public sealed record Decision(bool Approved, string By);

[JsonConverter(typeof(JsonStringEnumConverter<Stage>))]
public enum Stage { WaitingForApproval, Charging, Paid, Cancelling, Cancelled }

/// <param name="Reason">Why it was cancelled, in the words the customer reads.</param>
public sealed record FulfilmentStatus(Stage Stage, bool Reminded, string? DecidedBy, string? Reason);

/// <summary>
/// An order in instalments, top to bottom, as if nothing could ever crash (Lab 15). After a crash Temporal runs this method again
/// from the first line and feeds it the recorded results, so it must decide the same every time: no clock, no random, no I/O in here.
/// A change of this file must pass the replay of tests/ShopFlow.Component.Tests/Histories; use Workflow.Patched() where it cannot.
/// </summary>
[Workflow("Fulfilment")]
public sealed class FulfilmentWorkflow
{
    public const string TaskQueue = "fulfilment";

    /// <summary>No limit on the attempts: Payment being down for an hour is not a reason to lose an order.</summary>
    /// <remarks>
    /// CancellationToken.None: an operator can cancel the WAITING. Once a person has said yes, the charge runs to its end, or nobody
    /// would know whether money must go back. And the clean-up must run although the workflow is cancelled.
    /// </remarks>
    private static readonly ActivityOptions ToTheEnd = new()
    {
        StartToCloseTimeout = TimeSpan.FromSeconds(10),
        RetryPolicy = new() { InitialInterval = TimeSpan.FromMilliseconds(200), BackoffCoefficient = 2, MaximumInterval = TimeSpan.FromSeconds(30) },
        CancellationToken = CancellationToken.None,
    };

    private Stage _stage = Stage.WaitingForApproval;
    private Decision? _decision;
    private bool _reminded;
    private string? _reason;

    [WorkflowQuery]
    public FulfilmentStatus Status => new(_stage, _reminded, _decision?.By, _reason);

    [WorkflowRun]
    public async Task<FulfilmentStatus> RunAsync(InstallmentOrder order)
    {
        // The undo is known before the first step: the order exists and its stock is reserved, whatever happens in here.
        // A second step that needs an undo makes a stack out of this (Lab 15).
        Task UndoAsync(string reason) => Workflow.ExecuteActivityAsync((FulfilmentActivities a) => a.CancelOrderAsync(order.OrderId, reason), ToTheEnd);

        try
        {
            await WaitForApprovalAsync(order);
            _stage = Stage.Charging;
            await Workflow.ExecuteActivityAsync((FulfilmentActivities a) => a.ChargeDownPaymentAsync(order.OrderId, order.DownPayment), ToTheEnd);
            _stage = Stage.Paid;   // Payment has told Ordering, which confirms the order
            return Status;
        }
        catch (Exception e) when (ReasonToStop(e) is { } reason)
        {
            (_stage, _reason) = (Stage.Cancelling, reason);
            await UndoAsync(reason);
            _stage = Stage.Cancelled;
            if (TemporalException.IsCanceledException(e)) throw;   // Temporal should show "Canceled", not "Completed"
            return Status;
        }
    }

    /// <summary>An update: the person waits for the answer, and a refused update leaves no trace in the history.</summary>
    [WorkflowUpdate]
    public Task<FulfilmentStatus> DecideAsync(Decision decision)
    {
        _decision = decision;
        return Task.FromResult(Status);
    }

    [WorkflowUpdateValidator(nameof(DecideAsync))]
    public void ValidateDecide(Decision decision)
    {
        if (_decision is not null) throw new InvalidOperationException($"{_decision.By} has already decided.");
        if (_stage != Stage.WaitingForApproval) throw new InvalidOperationException($"The order is not waiting for approval any more (stage {_stage}).");
    }

    private async Task WaitForApprovalAsync(InstallmentOrder order)
    {
        var deadline = Workflow.UtcNow + order.Policy.Deadline;
        // A wait of three days is one timer in the database of Temporal. No thread, no memory in this process.
        if (!await Workflow.WaitConditionAsync(() => _decision is not null, order.Policy.RemindAfter))
        {
            await Workflow.ExecuteActivityAsync((FulfilmentActivities a) => a.RemindApproverAsync(order.OrderId), ToTheEnd);
            _reminded = true;
            var left = deadline - Workflow.UtcNow;
            if (left > TimeSpan.Zero) await Workflow.WaitConditionAsync(() => _decision is not null, left);
        }
        if (_decision is null) throw new OrderStopped("nobody approved the instalments in time");
        if (!_decision.Approved) throw new OrderStopped("the instalments were not approved");
    }

    private sealed class OrderStopped(string reason) : Exception(reason);

    /// <summary>Null for everything we did not foresee: a bug must not cancel orders. Temporal then retries until the bug is fixed.</summary>
    private static string? ReasonToStop(Exception e) => e switch
    {
        OrderStopped => e.Message,
        ActivityFailureException { InnerException: ApplicationFailureException { ErrorType: FulfilmentActivities.Refused } refused } => refused.Message,
        _ when TemporalException.IsCanceledException(e) => "stopped by ShopFlow",
        _ => null,
    };
}
