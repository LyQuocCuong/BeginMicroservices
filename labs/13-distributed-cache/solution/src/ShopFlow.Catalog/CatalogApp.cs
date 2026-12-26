using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.StackExchangeRedis;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using ShopFlow.Catalog.Caching;
using StackExchange.Redis;

namespace ShopFlow.Catalog;

public static class CatalogApp
{
    public static IServiceCollection AddCatalog(this IServiceCollection services, CatalogSettings settings)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddMetrics();
        services.AddSingleton(settings);
        services.AddSingleton<CatalogMetrics>();
        services.AddSingleton(_ => new NpgsqlDataSourceBuilder(settings.Database) { ConnectionStringBuilder = { MaxPoolSize = 30 } }.Build());
        services.AddSingleton<CatalogDatabase>();
        services.AddSingleton<DatabaseGate>();
        services.AddSingleton<Storefront>();
        services.AddSingleton<Checkout>();
        services.AddSingleton<PriceChanges>();
        services.AddHostedService(s => s.GetRequiredService<PriceChanges>());

        services.AddSingleton<IConnectionMultiplexer>(_ => ConnectionMultiplexer.Connect(RedisOptions(settings)));
        services.AddSingleton<IDistributedCache>(s =>
        {
            var redis = new RedisCache(new RedisCacheOptions
            {
                InstanceName = "catalog:",
                ConnectionMultiplexerFactory = () => Task.FromResult(s.GetRequiredService<IConnectionMultiplexer>()),
            });
            return settings.RedisGuard ? ActivatorUtilities.CreateInstance<GuardedRedis>(s, (IDistributedCache)redis) : redis;
        });
        services.AddHybridCache();   // finds IDistributedCache by itself and uses it as the second level

        services.AddSingleton<IPageCache>(s => settings.Level switch
        {
            0 => ActivatorUtilities.CreateInstance<NoCache>(s),
            1 or 2 => ActivatorUtilities.CreateInstance<CacheAside>(s),
            _ when !settings.ServeStale => ActivatorUtilities.CreateInstance<HybridPages>(s),
            _ => ActivatorUtilities.CreateInstance<StalePages>(s),
        });
        return services;
    }

    public static ConfigurationOptions RedisOptions(CatalogSettings settings)
    {
        var options = ConfigurationOptions.Parse(settings.Redis);
        options.AbortOnConnectFail = false;   // start without Redis, connect when it is back
        // By default commands wait in a backlog while the connection is down, until the timeout of 5 seconds.
        if (settings.RedisGuard) options.BacklogPolicy = BacklogPolicy.FailFast;
        return options;
    }

    public static void MapCatalog(this WebApplication app)
    {
        app.MapGet("/products/{id:int}", async (int id, int? customer, Storefront store, CancellationToken ct) =>
            customer is { } c ? Found(await store.GetForCustomerAsync(id, c, ct)) : Found(await store.GetProductAsync(id, ct)));
        app.MapGet("/categories/{category:int}", async (int category, int? page, Storefront store, CancellationToken ct) =>
            Found(await store.GetCategoryAsync(category, page ?? 0, ct)));
        app.MapPut("/products/{id:int}/price", async (int id, NewPrice body, PriceChanges prices, CancellationToken ct) =>
            await prices.ChangeAsync(id, body.Price, ct) ? Results.NoContent() : Results.NotFound());
        app.MapPost("/checkout", async (CheckoutRequest order, Checkout checkout, CancellationToken ct) =>
        {
            var result = await checkout.PlaceAsync(order, ct);
            return result.Outcome switch
            {
                CheckoutOutcome.Placed => Results.Created($"/orders/{order.OrderId}", result),
                CheckoutOutcome.PriceChanged => Results.Conflict(result),
                _ => Results.NotFound(),
            };
        });
        app.MapGet("/stats", (CatalogMetrics metrics) => metrics.Totals);
        app.MapGet("/health/live", () => "ok");   // on purpose without Redis: a dead cache must not take the shop out of rotation
    }

    private static IResult Found(object? value) => value is null ? Results.NotFound() : Results.Ok(value);

    public sealed record NewPrice(decimal Price);
}
