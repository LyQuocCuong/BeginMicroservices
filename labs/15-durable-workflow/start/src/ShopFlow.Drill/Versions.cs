using ShopFlow.Fulfilment;
using Temporalio.Workflows;

namespace ShopFlow.Drill;

// Other releases of the same process. They keep the name "Fulfilment", so a worker with one of them continues the orders of another.

/// <summary>Release 1: nobody has heard of a fraud check.</summary>
[Workflow("Fulfilment")]
public sealed class Release1 : FulfilmentWorkflow
{
    [WorkflowRun] public override Task<FulfilmentResult> RunAsync(FulfilmentOrder order) => base.RunAsync(order);
    protected override Task CheckFraudAsync(FulfilmentOrder order) => Task.CompletedTask;
}

/// <summary>Release 2 as it was first deployed: a new step in the middle, without Patched().</summary>
[Workflow("Fulfilment")]
public sealed class Release2WithoutPatch : FulfilmentWorkflow
{
    [WorkflowRun] public override Task<FulfilmentResult> RunAsync(FulfilmentOrder order) => base.RunAsync(order);

    protected override Task CheckFraudAsync(FulfilmentOrder order) => Workflow.ExecuteActivityAsync(
        (FulfilmentActivities a) => a.CheckFraudAsync(order.OrderId), new() { StartToCloseTimeout = TimeSpan.FromSeconds(10) });
}

/// <summary>Asks the clock of the machine whether the bank is open. Before opening time: a timer. In a replay after opening time: no timer.</summary>
[Workflow("Fulfilment")]
public sealed class WithMachineClock : FulfilmentWorkflow
{
    [WorkflowRun] public override Task<FulfilmentResult> RunAsync(FulfilmentOrder order) => base.RunAsync(order);

    protected override async Task WaitForBankHoursAsync(FulfilmentOrder order)
    {
        if (order.Policy.ChargeNotBefore is { } opening && DateTimeOffset.UtcNow < opening) await Workflow.DelayAsync(opening - DateTimeOffset.UtcNow);
    }
}
