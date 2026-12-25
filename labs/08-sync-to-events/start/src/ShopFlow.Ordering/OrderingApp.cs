using ShopFlow.Messaging;
using Wolverine;

namespace ShopFlow.Ordering;

/// <summary>How often somebody asked Ordering for the details of an order.</summary>
public sealed class Reads { public long Count; }

public static class OrderingApp
{
    public static async Task<WebApplication> BuildAsync(string[] args, Action<IServiceCollection>? configure = null)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        var settings = ServiceSettings.From(builder.Configuration);
        var db = await ServiceDatabase.OpenAsync(settings, "ordering", OrderStore.Tables + PriceCopy.Tables);

        builder.Services.AddSingleton(settings).AddSingleton(_ => db).AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<Outbox>().AddSingleton<OrderStore>().AddSingleton<PriceCopy>().AddSingleton<Prices>();
        builder.Services.AddSingleton<ServiceClients>().AddSingleton<Checkout>().AddSingleton<CheckoutChain>().AddSingleton<Reads>();
        builder.Services.AddHostedService<StopWithParent>().AddHostedService<PriceBootstrap>();
        configure?.Invoke(builder.Services);

        builder.UseWolverine(opts =>
        {
            opts.ApplicationAssembly = typeof(OrderingApp).Assembly;
            opts.UseShopFlowMessaging("ordering", db, settings);

            opts.PublishEvent<OrderPlaced>("shopflow.orders", "order.placed");
            opts.PublishEvent<OrderPlacedThin>("shopflow.orders", "order.placed");
            opts.PublishEvent<OrderCancelled>("shopflow.orders", "order.cancelled");

            opts.SubscribeTo("shopflow.catalog", "ordering.prices", "price.changed", "price.heartbeat").Sequential();
            opts.SubscribeTo("shopflow.payments", "ordering.payments", "payment.settled");
            opts.Discovery.IncludeType<PriceFeedHandler>().IncludeType<PaymentSettledHandler>();
        });

        var app = builder.Build();
        app.MapPost("/checkout", (CheckoutRequest request, Checkout checkout, CancellationToken ct) => AnswerAsync(() => checkout.PlaceAsync(request, ct)));
        app.MapPost("/checkout-chain", (CheckoutRequest request, CheckoutChain chain, CancellationToken ct) => AnswerAsync(() => chain.PlaceAsync(request, ct)));
        app.MapGet("/orders/{id:guid}", async (Guid id, OrderStore orders, Reads reads, CancellationToken ct) =>
        {
            Interlocked.Increment(ref reads.Count);
            return await orders.FindAsync(id, ct) is { } order ? Results.Ok(order) : Results.NotFound();
        });
        app.MapGet("/stats", (Reads reads) => new { orderReads = Interlocked.Read(ref reads.Count) });
        app.MapGet("/health", () => "ordering");
        return app;
    }

    private static async Task<IResult> AnswerAsync(Func<Task<CheckoutResult>> place)
    {
        try
        {
            return await place() switch
            {
                CheckoutResult.Placed => Results.StatusCode(StatusCodes.Status201Created),
                CheckoutResult.AlreadyPlaced => Results.Ok(),
                CheckoutResult.OutOfStock => Results.Conflict(),
                _ => Results.NotFound(),
            };
        }
        // A service this checkout cannot do without did not answer.
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { return Results.StatusCode(StatusCodes.Status503ServiceUnavailable); }
    }
}
