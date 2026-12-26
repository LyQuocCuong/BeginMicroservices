using ShopFlow.Messaging;

namespace ShopFlow.Ordering;

public sealed class PaymentListener(Bus bus, OrderBook book, ILogger<PaymentListener> log) : Listener<PaymentReceived>(bus, "payment-received", log)
{
    protected override Task HandleAsync(PaymentReceived payment, CancellationToken ct) => book.PaidAsync(payment, ct);
}

/// <summary>Looks into the outbox four times a second. This is technical waiting, so it uses the real clock, also in tests.</summary>
public sealed class OutboxSender(Bus bus, OrderBook book, ILogger<OutboxSender> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(250));
        while (await timer.WaitForNextTickAsync(stop))
            try { await book.SendWaitingAsync((queue, body) => bus.SendAsync(queue, body, stop), stop); }
            catch (Exception ex) when (!stop.IsCancellationRequested) { log.LogWarning("The outbox waits: {Reason}", ex.Message); }
    }
}

/// <summary>Cancels orders that nobody paid within 15 minutes.</summary>
public sealed class UnpaidOrders(OrderBook book, IConfiguration configuration, ILogger<UnpaidOrders> log) : BackgroundService
{
    private readonly TimeSpan window = configuration.GetValue("Ordering:PaymentWindow", TimeSpan.FromMinutes(15));

    // TODO Lab 19 (6): no test can wait 15 minutes. This is business time, so take the clock from outside (TimeProvider), also for the
    //   timer, and in POST /orders too. Trap: since .NET 10, ExecuteAsync starts on another thread. When does the timer exist?
    private readonly PeriodicTimer timer = new(TimeSpan.FromSeconds(1));

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        while (await timer.WaitForNextTickAsync(stop))
            try { await book.CancelUnpaidAsync(DateTimeOffset.UtcNow - window, stop); }
            catch (Exception ex) when (!stop.IsCancellationRequested) { log.LogWarning("Unpaid orders have to wait: {Reason}", ex.Message); }
    }

    public override void Dispose() { timer.Dispose(); base.Dispose(); }
}
