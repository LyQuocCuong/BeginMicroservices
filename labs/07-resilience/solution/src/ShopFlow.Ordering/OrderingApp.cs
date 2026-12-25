using System.Collections.Concurrent;
using ShopFlow.Resilience;

namespace ShopFlow.Ordering;

public sealed class OrderingOptions
{
    /// <summary>The design of the incident: keep the database transaction open while Payment is called.</summary>
    public bool HoldConnection { get; set; }

    /// <summary>Fallback with a business meaning: take the order, collect the money later.</summary>
    public bool AcceptPending { get; set; } = true;

    /// <summary>The most time one request may take here. 0 = no limit.</summary>
    public int BudgetMs { get; set; } = 10_000;

    /// <summary>Simulates one tired replica: this share of the order reads takes <see cref="SlowReadMs"/>.</summary>
    public double SlowReadRate { get; set; }
    public int SlowReadMs { get; set; } = 500;
}

public sealed class OrderingStats
{
    private readonly ConcurrentDictionary<string, long> _unknown = new();
    private long _reads;

    public void OnUnknown(string reason) => _unknown.AddOrUpdate(reason, 1, (_, n) => n + 1);
    public void OnRead() => Interlocked.Increment(ref _reads);

    /// <summary>Why Payment gave no answer, and how often.</summary>
    public IReadOnlyDictionary<string, long> Unknown => _unknown;
    public long Reads => Interlocked.Read(ref _reads);
}

public static class OrderingApp
{
    public static async Task<WebApplication> CreateAsync(string[] args, Action<WebApplicationBuilder>? configure = null)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = args, ContentRootPath = AppContext.BaseDirectory });
        builder.Logging.AddFilter("Microsoft", LogLevel.Warning).AddFilter("System.Net.Http", LogLevel.Warning).AddFilter("Polly", LogLevel.Error);
        configure?.Invoke(builder);

        var options = builder.Configuration.GetSection("Ordering").Get<OrderingOptions>() ?? new OrderingOptions();
        var protection = builder.Configuration.GetSection("PaymentCall").Get<CallProtection>() ?? new CallProtection();
        var db = await ServiceDatabase.OpenAsync(
            builder.Configuration.GetConnectionString("ordering") ?? throw new InvalidOperationException("ConnectionStrings:ordering is missing"),
            OrderStore.Schema);
        builder.Services.AddSingleton(_ => db);
        builder.Services.AddSingleton(options);
        builder.Services.AddSingleton<OrderingStats>();
        builder.Services.AddSingleton<OrderStore>();
        builder.Services.AddTransient<PlaceOrder>();
        builder.Services.AddSingleton<PendingPayments>();
        builder.Services.AddHostedService(s => s.GetRequiredService<PendingPayments>());

        var payment = builder.Services.AddHttpClient<PaymentClient>(http =>
        {
            http.BaseAddress = new(builder.Configuration["Services:Payment"] ?? "http://localhost:5172");
            if (protection.AttemptTimeoutMs > 0) http.Timeout = Timeout.InfiniteTimeSpan;   // the pipeline owns time now
        });
        payment.AddResilienceHandler("payment", pipeline => CallPipeline.Configure(pipeline, protection));
        payment.AddHttpMessageHandler(() => new BudgetHandler(protection.AttemptTimeout));   // after = inside: runs per attempt

        var app = builder.Build();
        app.UseRequestBudget(TimeSpan.FromMilliseconds(options.BudgetMs));

        // PUT with an id chosen by the caller: a repeated request is the same order (Lab 04).
        app.MapPut("/orders/{id:guid}", (Guid id, PlaceOrderRequest request, PlaceOrder placeOrder, CancellationToken ct) =>
            placeOrder.HandleAsync(id, request, ct));

        app.MapGet("/orders/{id:guid}", async (Guid id, OrderStore orders, OrderingStats stats, CancellationToken ct) =>
        {
            stats.OnRead();
            if (Random.Shared.NextDouble() < options.SlowReadRate) await Task.Delay(options.SlowReadMs, ct);
            return await orders.FindAsync(id, ct) is { } order ? Results.Ok(order) : Results.NotFound();
        });

        // The little number in the header of every page. It has nothing to do with Payment.
        app.MapGet("/orders/pending/count", (OrderStore orders, CancellationToken ct) => orders.CountPendingAsync(ct));
        app.MapGet("/stats", (OrderingStats stats) => stats);
        app.MapGet("/health/live", () => "alive");
        return app;
    }
}
