namespace ShopFlow.Shop;

public readonly record struct PriceChange(int ProductId, decimal Price, DateTime At);

/// <summary>Prices change all day long, and whoever wants to know about it subscribes.</summary>
public sealed class PriceFeed(IConfiguration configuration) : BackgroundService
{
    private readonly int _perSecond = configuration.GetValue("FEED_PER_SECOND", 50);

    public event Action<PriceChange>? Changed;

    public void Publish(PriceChange change) => Changed?.Invoke(change);

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(100));
        while (await timer.WaitForNextTickAsync(stop))
            for (var i = 0; i < _perSecond / 10; i++) Publish(new(Random.Shared.Next(1, Database.Products + 1), Random.Shared.Next(5, 50), DateTime.UtcNow));
    }
}
