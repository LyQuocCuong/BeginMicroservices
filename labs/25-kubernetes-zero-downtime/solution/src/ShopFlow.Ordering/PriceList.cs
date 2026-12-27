using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace ShopFlow.Ordering;

public sealed class ShopOptions
{
    /// <summary>Not "Version": the .NET images set DOTNET_VERSION, and that arrives here as the setting "VERSION".</summary>
    public string Release { get; set; } = "dev";
    /// <summary>Reading the prices of all products takes a while.</summary>
    public int WarmUpSeconds { get; set; } = 6;
    public int PriceListMb { get; set; } = 60;
    /// <summary>How long the app may finish what it has begun after SIGTERM. Longer than the slowest order.</summary>
    public int ShutdownSeconds { get; set; } = 15;
}

public sealed class PriceList
{
    private volatile byte[][]? _pages;
    public bool IsLoaded => _pages is not null;
    public void Use(byte[][] pages) => _pages = pages;
}

/// <summary>Fills the price list in the background: the web server is already listening while this runs.</summary>
public sealed class PriceListLoader(PriceList prices, ShopOptions options, ILogger<PriceListLoader> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stopping)
    {
        var pages = new byte[options.PriceListMb][];
        for (var i = 0; i < pages.Length; i++)
        {
            pages[i] = new byte[1 << 20];
            Random.Shared.NextBytes(pages[i]);        // touches the memory, so that it counts
            await Task.Delay(options.WarmUpSeconds * 1000 / pages.Length, stopping);
        }
        prices.Use(pages);
        log.LogInformation("Price list loaded, {Megabytes} MB", options.PriceListMb);
    }
}

public sealed class PriceListIsLoaded(PriceList prices) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct) =>
        Task.FromResult(prices.IsLoaded ? HealthCheckResult.Healthy() : HealthCheckResult.Unhealthy("The price list is still loading."));
}
