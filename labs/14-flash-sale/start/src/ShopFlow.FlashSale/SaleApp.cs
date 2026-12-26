using Npgsql;
using ShopFlow.FlashSale.Desks;
using ShopFlow.FlashSale.Handover;
using StackExchange.Redis;

namespace ShopFlow.FlashSale;

public sealed record BuyRequest(long CustomerId, string? Pass = null);

public static class SaleApp
{
    public static WebApplication Build(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        var settings = builder.Configuration.GetSection("Sale").Get<SaleSettings>() ?? throw new InvalidOperationException("Section Sale is missing.");
        builder.Services.AddSale(settings);
        if (settings.Desk == DeskKind.RedisLua) builder.Services.AddHostedService<HandoverWorker>();
        builder.Services.ConfigureHttpJsonOptions(options => options.SerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter()));
        var app = builder.Build();
        app.MapSale();
        return app;
    }

    public static IServiceCollection AddSale(this IServiceCollection services, SaleSettings settings)
    {
        services.AddSingleton(settings);
        services.AddSingleton(_ => new NpgsqlDataSourceBuilder(settings.Database).Build());
        services.AddSingleton<IConnectionMultiplexer>(_ =>
        {
            var options = ConfigurationOptions.Parse(settings.Redis);
            options.AbortOnConnectFail = false;
            options.BacklogPolicy = BacklogPolicy.FailFast;   // Redis away: say "busy" now, not in five seconds
            return ConnectionMultiplexer.Connect(options);
        });
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<ITrouble, Trouble>();
        services.AddSingleton<SaleKeys>().AddSingleton<SaleCounters>().AddSingleton<SaleDatabase>().AddSingleton<SaleLock>();
        services.AddSingleton<OrderHandover>().AddSingleton<Reconciler>().AddSingleton<SaleOffice>().AddSingleton<WaitingRoom>();
        services.AddSingleton<ISaleDesk>(provider => (ISaleDesk)ActivatorUtilities.CreateInstance(provider, settings.Desk switch
        {
            DeskKind.Naive => typeof(NaiveDesk),
            DeskKind.RowLock => typeof(RowLockDesk),
            DeskKind.Optimistic => typeof(OptimisticDesk),
            DeskKind.Conditional => typeof(ConditionalDesk),
            DeskKind.RedisLock => typeof(RedisLockDesk),
            DeskKind.RedisLua => typeof(RedisLuaDesk),
            DeskKind.RedisTwoSteps => typeof(RedisTwoStepsDesk),
            _ => throw new ArgumentOutOfRangeException(nameof(settings), settings.Desk, "Unknown desk."),
        }));
        return services;
    }

    private static void MapSale(this WebApplication app)
    {
        app.MapGet("/health/live", () => "ok");
        app.MapGet("/sale/status", (SaleOffice office, CancellationToken ct) => office.StateAsync(ct));
        // The customer id would come from the access token (Lab 16). Here it is part of the request.
        app.MapGet("/sale/queue/{customerId:long}", (long customerId, WaitingRoom room) => room.AskAsync(customerId));
        app.MapPost("/sale/buy", BuyAsync);
        app.MapGet("/products/{id:int}", async (int id, SaleDatabase database, CancellationToken ct) =>
            await database.ProductNameAsync(id, ct) is { } name ? Results.Ok(new { id, name }) : Results.NotFound());
    }

    private static async Task<IResult> BuyAsync(BuyRequest request, SaleSettings settings, ISaleDesk desk, WaitingRoom room, HttpContext http)
    {
        if (settings.WaitingRoom && !room.IsValid(request.Pass, request.CustomerId))
            return Results.Json(new { outcome = "NoPass", queue = $"/sale/queue/{request.CustomerId}" }, statusCode: StatusCodes.Status403Forbidden);

        BuyOutcome outcome;
        try { outcome = await desk.BuyAsync(request.CustomerId, http.RequestAborted); }
        // No free connection in time, database or Redis away. We do not know more than the customer does: come again.
        catch (Exception ex) when (ex is NpgsqlException { IsTransient: true } or NpgsqlException { InnerException: TimeoutException } or RedisException or RedisTimeoutException)
        {
            outcome = BuyOutcome.Busy;
        }
        if (outcome == BuyOutcome.SoldOut && settings.WaitingRoom) await room.SoldOutAsync();
        return Results.Json(new { outcome }, statusCode: outcome switch
        {
            BuyOutcome.Sold or BuyOutcome.AlreadyBought => StatusCodes.Status200OK,
            BuyOutcome.Reserved => StatusCodes.Status202Accepted,
            BuyOutcome.SoldOut => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status503ServiceUnavailable,
        });
    }
}
