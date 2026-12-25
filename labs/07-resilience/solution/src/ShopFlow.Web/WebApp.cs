using System.Net;
using Microsoft.Extensions.Http.Resilience;
using Polly;
using ShopFlow.Resilience;

namespace ShopFlow.Web;

public sealed class WebOptions
{
    /// <summary>How long a customer may wait for one page. The budget of the whole chain starts here. 0 = no limit.</summary>
    public int BudgetMs { get; set; } = 2500;

    /// <summary>Order page: send a second, identical read after this time (hedging). 0 = off.</summary>
    public int HedgeAfterMs { get; set; }
}

public sealed record Checkout(Guid OrderId, string Sku, decimal Total);

public static class WebApp
{
    private const string Checkouts = "ordering-checkout";
    private const string Reads = "ordering-read";
    private static readonly string[] Products = ["PHONE", "CASE", "CHARGER"];

    public static WebApplication Create(string[] args, Action<WebApplicationBuilder>? configure = null)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = args, ContentRootPath = AppContext.BaseDirectory });
        builder.Logging.AddFilter("Microsoft", LogLevel.Warning).AddFilter("System.Net.Http", LogLevel.Warning).AddFilter("Polly", LogLevel.Error);
        configure?.Invoke(builder);

        var options = builder.Configuration.GetSection("Web").Get<WebOptions>() ?? new WebOptions();
        var checkoutCall = builder.Configuration.GetSection("CheckoutCall").Get<CallProtection>() ?? new CallProtection();
        void Address(HttpClient http) => http.BaseAddress = new(builder.Configuration["Services:Ordering"] ?? "http://localhost:5171");

        // Two clients for one service: what is safe for a read is not automatically safe for an order.
        var checkouts = builder.Services.AddHttpClient(Checkouts, Address);
        checkouts.AddResilienceHandler("checkout", pipeline => CallPipeline.Configure(pipeline, checkoutCall));
        checkouts.AddHttpMessageHandler(() => new BudgetHandler(checkoutCall.AttemptTimeout));

        var reads = builder.Services.AddHttpClient(Reads, Address);
        if (options.HedgeAfterMs > 0)
            reads.AddStandardHedgingHandler().Configure(hedging =>
            {
                hedging.Hedging.Delay = TimeSpan.FromMilliseconds(options.HedgeAfterMs);
                hedging.Hedging.MaxHedgedAttempts = 1;   // one extra request, not ten
            });
        reads.AddHttpMessageHandler(() => new BudgetHandler(TimeSpan.FromSeconds(100)));

        var app = builder.Build();
        app.UseRequestBudget(TimeSpan.FromMilliseconds(options.BudgetMs));

        // Home page. Needs one number from Ordering, nothing from Payment.
        app.MapGet("/", (IHttpClientFactory clients, CancellationToken ct) => CallAsync(async () =>
            Results.Ok(new { products = Products, pendingOrders = await clients.CreateClient(Reads).GetFromJsonAsync<long>("/orders/pending/count", ct) }), ct));

        app.MapGet("/orders/{id:guid}", (Guid id, IHttpClientFactory clients, CancellationToken ct) => CallAsync(async () =>
            await PassOnAsync(await clients.CreateClient(Reads).GetAsync($"/orders/{id}", ct), ct), ct));

        app.MapPost("/checkout", (Checkout checkout, IHttpClientFactory clients, CancellationToken ct) => CallAsync(async () =>
            await PassOnAsync(await clients.CreateClient(Checkouts)
                .PutAsJsonAsync($"/orders/{checkout.OrderId}", new { checkout.Sku, checkout.Total }, ct), ct), ct));

        app.MapGet("/health/live", () => "alive");
        return app;
    }

    private static async Task<IResult> PassOnAsync(HttpResponseMessage response, CancellationToken ct)
    {
        using (response)
            return Results.Text(await response.Content.ReadAsStringAsync(ct), response.Content.Headers.ContentType?.ToString(), statusCode: (int)response.StatusCode);
    }

    private static async Task<IResult> CallAsync(Func<Task<IResult>> call, CancellationToken ct)
    {
        try
        {
            return await call();
        }
        catch (Exception ex) when (ex is HttpRequestException or ExecutionRejectedException || (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            return Results.Problem("Please try again in a moment", statusCode: (int)HttpStatusCode.ServiceUnavailable);
        }
    }
}
