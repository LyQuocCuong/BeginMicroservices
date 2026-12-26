using ShopFlow.Drill;
using ShopFlow.Fulfilment;
using Temporalio.Worker;

namespace ShopFlow.Lab15.Tests;

public sealed class T5_ClockTests(LabFixture lab) : FulfilmentTest(lab)
{
    [Fact]
    public async Task The_same_history_gives_the_same_decisions_tomorrow()
    {
        var order = Order(policy: Patient with { ChargeNotBefore = DateTimeOffset.UtcNow.AddSeconds(2) });
        (await RunAsync(order)).Reason.ShouldBeNull();
        // The replay runs after the bank has opened.
        var history = await Desk.Handle(order.OrderId).FetchHistoryAsync();
        await new WorkflowReplayer(new WorkflowReplayerOptions().AddWorkflow<FulfilmentWorkflow>()).ReplayWorkflowAsync(history, cancellationToken: TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task The_clock_of_the_machine_works_until_the_first_replay()
    {
        var order = Order(policy: Patient with { ChargeNotBefore = DateTimeOffset.UtcNow.AddSeconds(2) });
        var result = await WithWorkerAsync<WithMachineClock, FulfilmentResult>(async () => { await Desk.StartAsync(order); return await Desk.ResultAsync(order.OrderId); });
        result.Reason.ShouldBeNull();   // no error at all, which is why nobody notices

        var history = await Desk.Handle(order.OrderId).FetchHistoryAsync();
        var replay = await new WorkflowReplayer(new WorkflowReplayerOptions().AddWorkflow<WithMachineClock>()).ReplayWorkflowAsync(history, throwOnReplayFailure: false, TestContext.Current.CancellationToken);
        replay.ReplayFailure.ShouldNotBeNull().ToString().ShouldContain("ondeterminis");
    }
}
