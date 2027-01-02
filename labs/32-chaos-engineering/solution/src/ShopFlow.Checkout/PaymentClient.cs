using Polly;
using Polly.Timeout;

namespace ShopFlow.Checkout;

public sealed class PaymentClient(HttpClient http)
{
    /// <summary>How long a customer waits for Payment, all attempts together. After that the order is accepted, and the money comes later.</summary>
    public static readonly TimeSpan Patience = TimeSpan.FromMilliseconds(800);

    /// <summary>True: charged. False: not charged, or nobody knows. Asking again with the same id is safe.</summary>
    public async Task<bool> ChargeAsync(Guid order, string card, decimal amount, CancellationToken ct)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Put, $"/charges/{order}") { Content = JsonContent.Create(new { card, amount }) };
            // How long we wait, and not until when. Two machines never agree on what time it is.
            request.Headers.Add("X-Timeout-Ms", $"{Patience.TotalMilliseconds:0}");
            using var answer = await http.SendAsync(request, ct);
            return answer.IsSuccessStatusCode;
        }
        catch (Exception problem) when (problem is HttpRequestException or ExecutionRejectedException) { return false; }
    }
}

/// <summary>Collects the money for orders that were accepted while Payment did not answer.</summary>
public sealed class CollectLater(IServiceProvider services, ILogger<CollectLater> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stopping)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        while (await timer.WaitForNextTickAsync(stopping))
            try { await RunAsync(stopping); }
            catch (Exception problem) when (problem is not OperationCanceledException) { log.LogWarning("Later again: {Problem}", problem.Message); }
    }

    // Both pods may take the same order. That costs a call and no money, because the id is the same.
    private async Task RunAsync(CancellationToken ct)
    {
        await using var scope = services.CreateAsyncScope();
        var (store, payment) = (scope.ServiceProvider.GetRequiredService<IOrderStore>(), scope.ServiceProvider.GetRequiredService<PaymentClient>());
        foreach (var order in await store.UnpaidAsync(TimeSpan.FromSeconds(3), ct))
        {
            if (!await payment.ChargeAsync(order.Id, order.Card, order.Amount, ct)) return;       // still down. No need to ask for the other 199.
            await store.PaidAsync(order.Id, ct);
        }
    }
}
