using ShopFlow.Messaging;
using Wolverine;

namespace ShopFlow.Services;

public static class ServiceApp
{
    public static async Task<WebApplication> BuildAsync(string role, string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        var settings = ServiceSettings.From(builder.Configuration);
        var tables = role switch { "catalog" => Catalog.Tables, "inventory" => Inventory.Tables, _ => Journal.Tables };
        var db = await ServiceDatabase.OpenAsync(settings, role, tables);

        builder.Services.AddSingleton(settings).AddSingleton(_ => db).AddSingleton(TimeProvider.System).AddSingleton<Outbox>();
        builder.Services.AddHostedService<StopWithParent>();
        switch (role)
        {
            case "catalog": builder.Services.AddSingleton<Catalog>().AddHostedService<PriceHeartbeat>(); break;
            case "inventory": builder.Services.AddSingleton<Inventory>(); break;
            default: builder.Services.AddSingleton(Subscriber.Get(role)).AddSingleton<Journal>().AddSingleton<OrderWork>().AddSingleton<OrderingClient>(); break;
        }

        builder.UseWolverine(opts =>
        {
            opts.ApplicationAssembly = typeof(ServiceApp).Assembly;
            opts.UseShopFlowMessaging(role, db, settings);
            switch (role)
            {
                case "catalog":
                    opts.PublishEvent<PriceChanged>("shopflow.catalog", "price.changed");
                    opts.PublishEvent<PriceFeedHeartbeat>("shopflow.catalog", "price.heartbeat");
                    break;
                case "inventory":
                    opts.SubscribeTo("shopflow.orders", "inventory.orders", "order.cancelled");
                    opts.Discovery.IncludeType<OrderCancelledHandler>();
                    break;
                default:
                    if (role == "payment") opts.PublishEvent<PaymentSettled>("shopflow.payments", "payment.settled");
                    opts.SubscribeTo("shopflow.orders", $"{role}.orders", "order.placed");
                    opts.Discovery.IncludeType<OrderPlacedHandler>().IncludeType<OrderPlacedThinHandler>();
                    break;
            }
        });

        var app = builder.Build();
        app.MapGet("/health", () => role);

        // The lab breaks services on purpose: --Lab:FailureRate=0.01 answers 1% of the calls with 503.
        var failureRate = builder.Configuration.GetValue<double>("Lab:FailureRate");
        if (failureRate > 0) app.Use((context, next) =>
        {
            if (context.Request.Path.Value is "/health" or "/stats" || Random.Shared.NextDouble() >= failureRate) return next(context);
            context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            return Task.CompletedTask;
        });

        switch (role)
        {
            case "catalog":
                app.MapGet("/prices", (Catalog catalog) => catalog.SnapshotAsync());
                app.MapGet("/prices/{sku}", async (string sku, Catalog catalog) => await catalog.FindAsync(sku) is { } price ? Results.Ok(price) : Results.NotFound());
                app.MapPut("/prices/{sku}", async (string sku, NewPrice price, Catalog catalog) => await catalog.ChangeAsync(sku, price.Amount) is { } changed ? Results.Ok(changed) : Results.NotFound());
                break;
            case "inventory":
                app.MapPost("/reservations", async (Reservation reservation, Inventory inventory) =>
                    await inventory.ReserveAsync(reservation) ? Results.NoContent() : Results.Conflict());
                app.MapDelete("/reservations/{orderId:guid}", (Guid orderId, Inventory inventory) => inventory.ReleaseAsync(orderId));
                app.MapGet("/stock/{sku}", (string sku, Inventory inventory) => inventory.AvailableAsync(sku));
                break;
            default:
                app.MapPost("/work", (OrderPlaced order, OrderWork work, CancellationToken ct) => work.DoAsync(order, ct));   // the old way in
                app.MapGet("/stats", (Journal journal) => journal.StatsAsync());
                break;
        }
        return app;
    }

    public sealed record NewPrice(decimal Amount);
}
