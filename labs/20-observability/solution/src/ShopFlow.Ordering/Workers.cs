using ShopFlow.Messaging;

namespace ShopFlow.Ordering;

public sealed class OrderSettings
{
    public TimeSpan WaitingTooLong { get; set; } = TimeSpan.FromMinutes(1);
}

public sealed class OutboxRelay(OrderBook orders, Producer producer, ILogger<OutboxRelay> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var sent = 0;
            try { sent = await orders.SendWaitingAsync((topic, key, body, traceParent) => producer.SendAsync(topic, key, body, traceParent, ct), ct); }
            catch (Exception e) when (!ct.IsCancellationRequested) { log.LogWarning(e, "Could not send the waiting messages, next try in a moment"); }
            if (sent == 0) await Task.Delay(100, ct).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }
}

public sealed class PaymentResults(KafkaSettings kafka, OrderBook orders, OrderMetrics metrics, TimeProvider clock, ILogger<PaymentResults> log)
    : Consumer<PaymentFinished>(kafka, Topics.Payments, "ordering", readers: 2, log)
{
    protected override async Task HandleAsync(PaymentFinished payment, CancellationToken ct)
    {
        if (await orders.FinishAsync(payment.OrderId, payment.Result, ct) is not { } order) return;
        // Measured inside the span of this message. That is how the measurement knows its trace (exemplar).
        metrics.Finished(order.Status, clock.GetUtcNow() - order.PlacedAt);
        log.LogInformation("Order is {Status}", order.Status);
    }
}

/// <summary>Silence is the worst error: nobody logs what did not happen. So we count it.</summary>
public sealed class WaitingOrders(OrderBook orders, OrderMetrics metrics, OrderSettings settings, TimeProvider clock, ILogger<WaitingOrders> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try { metrics.Waiting(await orders.CountPendingAsync(clock.GetUtcNow() - settings.WaitingTooLong, ct)); }
            catch (Exception e) when (!ct.IsCancellationRequested) { log.LogWarning(e, "Could not count the waiting orders"); }
            await Task.Delay(TimeSpan.FromSeconds(5), ct).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }
}
