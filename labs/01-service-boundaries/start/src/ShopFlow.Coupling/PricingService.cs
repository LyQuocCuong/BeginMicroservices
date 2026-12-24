using System.Diagnostics;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace ShopFlow.Coupling;

/// <summary>A real Kestrel server on a real socket. It counts what it receives; an optional delay stands in for a network.</summary>
public sealed class PricingService : IAsyncDisposable
{
    private readonly WebApplication _app;
    private int _requests;

    public int Requests => Volatile.Read(ref _requests);
    public Uri Address => new(_app.Urls.First());

    private PricingService(WebApplication app) => _app = app;

    public static async Task<PricingService> StartAsync(string url, DayOfWeek day, TimeSpan networkDelay = default)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls(url);
        var app = builder.Build();
        var service = new PricingService(app);

        app.Use(async (context, next) =>
        {
            Interlocked.Increment(ref service._requests);
            // Busy-wait on purpose: Task.Delay(1) really waits for the next timer tick, up to 15 ms later on Windows.
            var arrived = Stopwatch.GetTimestamp();
            while (Stopwatch.GetElapsedTime(arrived) < networkDelay) Thread.SpinWait(50);
            await next(context);
        });
        app.MapGet("/prices/{sku}", (string sku) => new Amount(PricingRules.Price(sku)));
        app.MapGet("/promotion", () => new Amount(PricingRules.PromotionRate(day)));
        app.MapGet("/tiers/{customerId}", (string customerId) => new Amount(PricingRules.TierRate(customerId)));
        app.MapGet("/coupons/{coupon}", (string coupon) => new Amount(PricingRules.CouponValue(coupon)));
        app.MapGet("/shipping/{city}", (string city) => new Amount(PricingRules.ShippingFee(city)));
        app.MapPost("/quotes", (Cart cart) => new Amount(PricingRules.Quote(cart, day)));

        await app.StartAsync();
        return service;
    }

    public ValueTask DisposeAsync() => _app.DisposeAsync();
}
