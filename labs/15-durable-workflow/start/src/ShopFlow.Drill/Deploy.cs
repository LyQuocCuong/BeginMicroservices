using ShopFlow.Fulfilment;
using Temporalio.Api.Enums.V1;
using static ShopFlow.Drill.Bench;

namespace ShopFlow.Drill;

public static class Deploy
{
    /// <summary>Orders wait for the bank while a new step is deployed in front of the place where they stand.</summary>
    public static async Task NewStepAsync(Bench bench)
    {
        var (queue, order) = Prepare("deploy");
        await bench.WithReleaseAsync<Release1>(queue, () => WaitForBankAsync(bench, queue, order));
        Say("release 1 stopped, the order waits for the bank");
        await bench.WithReleaseAsync<Release2WithoutPatch>(queue, () => ShowFailureAsync(bench, order));
        await bench.WithReleaseAsync<FulfilmentWorkflow>(queue, () => FinishAsync(bench, order, "release 2 with Patched()"));
    }

    public static async Task MachineClockAsync(Bench bench)
    {
        var (queue, order) = Prepare("clock");
        await bench.WithReleaseAsync<WithMachineClock>(queue, () => WaitForBankAsync(bench, queue, order));
        Say("worker stopped (a normal deploy, no code change), the order waits for the bank");
        await Task.Delay(TimeSpan.FromSeconds(6));
        Say("the bank is open now, the same code starts again");
        await bench.WithReleaseAsync<WithMachineClock>(queue, () => ShowFailureAsync(bench, order));
        await bench.WithReleaseAsync<FulfilmentWorkflow>(queue, () => FinishAsync(bench, order, "the version with Workflow.UtcNow"));
    }

    public static async Task RecordAsync(Bench bench, string file)
    {
        var order = new FulfilmentOrder($"SO-recorded-{Run}", "PHONE", 1, 500m, 12, FulfilmentPolicy.Standard);
        var queue = $"record-{Run}";
        await bench.WithReleaseAsync<Release1>(queue, async () =>
        {
            await bench.DeskOf(queue).StartAsync(order);
            while (await bench.Desk.DecideAsync(order.OrderId, new(true, "Hoa")) is not null) await Task.Delay(100);
            await bench.Desk.ResultAsync(order.OrderId);
        });
        await File.WriteAllTextAsync(file, (await bench.Desk.Handle(order.OrderId).FetchHistoryAsync()).ToJson());
        Say($"written to {file}");
    }

    private static (string, FulfilmentOrder) Prepare(string kind) => ($"{kind}-{Run}",
        Order(kind, 1, 0, FulfilmentPolicy.Standard with { ChargeNotBefore = DateTimeOffset.UtcNow.AddSeconds(5) }));

    private static async Task WaitForBankAsync(Bench bench, string queue, FulfilmentOrder order)
    {
        await bench.DeskOf(queue).StartAsync(order);
        while (!(await EventsAsync(bench, order)).Any(e => e.EventType == EventType.TimerStarted)) await Task.Delay(100);
    }

    private static async Task ShowFailureAsync(Bench bench, FulfilmentOrder order)
    {
        while (true)
        {
            if ((await EventsAsync(bench, order)).LastOrDefault(e => e.WorkflowTaskFailedEventAttributes is not null) is { } failed)
            {
                Say($"  {failed.WorkflowTaskFailedEventAttributes.Cause}: {failed.WorkflowTaskFailedEventAttributes.Failure.Message}");
                await Task.Delay(3000);
                Say($"  3 s later the order is still {(await bench.Desk.Handle(order.OrderId).DescribeAsync()).Status}, charged {bench.Books.Ledger(order.OrderId).Charges} times");
                return;
            }
            await Task.Delay(200);
        }
    }

    private static async Task FinishAsync(Bench bench, FulfilmentOrder order, string release)
    {
        var result = await bench.Desk.ResultAsync(order.OrderId);
        var ledger = bench.Books.Ledger(order.OrderId);
        Say($"{release}: {result.Tracking ?? result.Reason}, charged {ledger.Charges} times, fraud checks {ledger.FraudChecks}");
    }

    private static async Task<IReadOnlyCollection<Temporalio.Api.History.V1.HistoryEvent>> EventsAsync(Bench bench, FulfilmentOrder order) =>
        (await bench.Desk.Handle(order.OrderId).FetchHistoryAsync()).Events;
}
