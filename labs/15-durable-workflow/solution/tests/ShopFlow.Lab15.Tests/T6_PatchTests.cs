using ShopFlow.Drill;
using ShopFlow.Fulfilment;
using Temporalio.Common;
using Temporalio.Worker;

namespace ShopFlow.Lab15.Tests;

/// <summary>The history file was recorded with Release1. Tests like the first one belong in the CI of every team with long-running workflows.</summary>
public sealed class T6_PatchTests(LabFixture lab) : FulfilmentTest(lab)
{
    private static WorkflowHistory Recorded => WorkflowHistory.FromJson("recorded", File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Histories", "release1-approved.json")));

    private static async Task<string?> ReplayAsync<TWorkflow>(WorkflowHistory history) =>
        (await new WorkflowReplayer(new WorkflowReplayerOptions().AddWorkflow<TWorkflow>()).ReplayWorkflowAsync(history, throwOnReplayFailure: false)).ReplayFailure?.ToString();

    [Fact]
    public async Task The_new_release_can_continue_an_order_of_the_old_one() => (await ReplayAsync<FulfilmentWorkflow>(Recorded)).ShouldBeNull();

    [Fact]
    public async Task Without_a_patch_it_cannot() => (await ReplayAsync<Release2WithoutPatch>(Recorded))!.ShouldContain("ondeterminis");

    [Fact]
    public async Task New_orders_get_the_new_step()
    {
        var honest = Order();
        var crook = Order("fraud");
        await RunAsync(honest);
        (await RunAsync(crook)).Reason.ShouldBe("Fraud suspected");
        (Books.Ledger(honest.OrderId).FraudChecks, Books.Ledger(crook.OrderId).FraudChecks, Books.Ledger(crook.OrderId).Charges).ShouldBe((1, 1, 0));
    }

    [Fact]
    public async Task An_order_that_waits_during_the_deploy_gets_the_new_step_as_well()
    {
        // Release 1 has not reached the place of the new step yet, so nothing in its history contradicts it.
        var order = Order(months: 12);
        await WithWorkerAsync<Release1, int>(async () => { await Desk.StartAsync(order); await UntilAsync(order, Stage.WaitingForApproval); return 0; });
        await WithWorkerAsync(async () =>
        {
            (await Desk.DecideAsync(order.OrderId, new(true, "Hoa"))).ShouldBeNull();
            (await Desk.ResultAsync(order.OrderId)).Reason.ShouldBeNull();
        });
        Books.Ledger(order.OrderId).FraudChecks.ShouldBe(1);
    }

    [Fact]
    public async Task An_order_that_waits_for_the_bank_during_the_deploy_finishes_without_it()
    {
        var order = Order(policy: Patient with { ChargeNotBefore = DateTimeOffset.UtcNow.AddSeconds(4) });
        await WithWorkerAsync<Release1, int>(async () => { await Desk.StartAsync(order); await UntilAsync(order, Stage.WaitingForBank); return 0; });
        await WithWorkerAsync(async () => (await Desk.ResultAsync(order.OrderId)).Reason.ShouldBeNull());
        var ledger = Books.Ledger(order.OrderId);
        (ledger.FraudChecks, ledger.Charges, ledger.Shipped).ShouldBe((0, 1, true));
    }
}
