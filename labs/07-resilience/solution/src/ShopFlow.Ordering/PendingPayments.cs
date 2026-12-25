using ShopFlow.Resilience;

namespace ShopFlow.Ordering;

/// <summary>Finishes orders whose payment was "unknown". It shares the bulkhead and the circuit breaker with the live checkouts.</summary>
public sealed class PendingPayments(OrderStore orders, PaymentClient payments, OrderingOptions options, ILogger<PendingPayments> logger)
    : BackgroundService
{
    private const int BatchSize = 40;
    private const int InParallel = 4;   // on purpose slow: the backlog must not knock over a Payment that has just recovered

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.AcceptPending) return;
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await RunOnceAsync(TimeSpan.FromSeconds(5), stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Could not work on pending payments, next try in a second");
            }
        }
    }

    /// <returns>How many orders got a final status.</returns>
    public async Task<int> RunOnceAsync(TimeSpan untouched, CancellationToken ct)
    {
        var finished = 0;
        var stop = false;
        var batch = await orders.TakePendingAsync(untouched, BatchSize, ct);
        await Parallel.ForEachAsync(batch, new ParallelOptions { MaxDegreeOfParallelism = InParallel, CancellationToken = ct }, async (order, token) =>
        {
            if (Volatile.Read(ref stop)) return;
            RequestBudget.Start(TimeSpan.FromSeconds(5));
            switch (await payments.ChargeAsync(order, token))
            {
                case PaymentAnswer.Paid: await orders.FinishAsync(order.Id, OrderStatus.Paid, token); break;
                case PaymentAnswer.Declined: await orders.FinishAsync(order.Id, OrderStatus.Declined, token); break;
                default: Volatile.Write(ref stop, true); return;   // still ill: leave the rest for the next round
            }
            Interlocked.Increment(ref finished);
        });
        return finished;
    }
}
