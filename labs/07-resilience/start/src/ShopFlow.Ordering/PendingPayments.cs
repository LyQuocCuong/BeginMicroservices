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
    public Task<int> RunOnceAsync(TimeSpan untouched, CancellationToken ct)
    {
        // TODO Lab 07 (7): take a batch (OrderStore.TakePendingAsync), charge at most InParallel orders at a time and write the final status.
        //   There is no customer here, so nobody has started a RequestBudget: start one per order.
        //   The first "Unknown" means Payment is still ill: leave the rest of the batch for the next round.
        _ = (orders, payments);   // delete this line
        return Task.FromResult(0);
    }
}
