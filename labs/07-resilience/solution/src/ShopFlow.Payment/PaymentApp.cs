using Microsoft.Extensions.DependencyInjection.Extensions;
using ShopFlow.Resilience;

namespace ShopFlow.Payment;

public sealed class PaymentOptions
{
    /// <summary>Charges the bank lets us run at the same time.</summary>
    public int Sessions { get; set; } = 10;

    /// <summary>Requests that may wait for a session. 0 = no limit.</summary>
    public int MaxWaiting { get; set; } = 20;

    /// <summary>Leave the waiting line when the caller's budget is spent.</summary>
    public bool DropExpired { get; set; } = true;

    public int ProviderAttempts { get; set; } = 1;
}

public sealed record PaymentStats(long Requests, long ProviderCalls, long Charges, long Waiting, long Shed, long Expired);

public static class PaymentApp
{
    private sealed record ChargeRequest(decimal Amount);

    public static async Task<WebApplication> CreateAsync(string[] args, Action<WebApplicationBuilder>? configure = null)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = args, ContentRootPath = AppContext.BaseDirectory });
        builder.Logging.AddFilter("Microsoft", LogLevel.Warning);
        configure?.Invoke(builder);

        var options = builder.Configuration.GetSection("Payment").Get<PaymentOptions>() ?? new PaymentOptions();
        var db = await ServiceDatabase.OpenAsync(
            builder.Configuration.GetConnectionString("payment") ?? throw new InvalidOperationException("ConnectionStrings:payment is missing"),
            PaymentStore.Schema);
        builder.Services.AddSingleton(_ => db);
        builder.Services.AddSingleton(options);
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<PaymentStore>();
        builder.Services.AddSingleton<ProviderGate>();
        builder.Services.AddSingleton<SimulatedCardProvider>();
        builder.Services.TryAddSingleton<ICardProvider>(s => s.GetRequiredService<SimulatedCardProvider>());
        builder.Services.AddSingleton<ChargePayment>();
        var app = builder.Build();

        long requests = 0;
        app.UseRequestBudget(options.DropExpired ? TimeSpan.FromSeconds(10) : TimeSpan.Zero);

        // PUT with the order's id: the address is the idempotency key.
        app.MapPut("/payments/{orderId:guid}", async (Guid orderId, ChargeRequest request, ChargePayment charge, HttpContext http, CancellationToken ct) =>
        {
            Interlocked.Increment(ref requests);
            try
            {
                var (outcome, payment) = await charge.HandleAsync(orderId, request.Amount, ct);
                return outcome switch
                {
                    ChargeOutcome.Charged => Results.Ok(payment),
                    ChargeOutcome.Declined => Results.Problem("The card was declined", statusCode: 402),
                    _ => Results.Problem("This order was already charged with another amount", statusCode: 422),
                };
            }
            catch (OverloadedException ex)
            {
                http.Response.Headers.RetryAfter = "1";
                return Results.Problem(ex.Message, statusCode: 503);
            }
            catch (ProviderException ex)
            {
                return Results.Problem(ex.Message, statusCode: 502);
            }
        });
        app.MapGet("/payments/{orderId:guid}", async (Guid orderId, PaymentStore payments, CancellationToken ct) =>
            await payments.FindAsync(orderId, ct) is { } payment ? Results.Ok(payment) : Results.NotFound());

        app.MapPut("/simulator", (SimulatorSettings settings, SimulatedCardProvider provider) => provider.Settings = settings);
        app.MapGet("/stats", (SimulatedCardProvider provider, ProviderGate gate) =>
            new PaymentStats(Interlocked.Read(ref requests), provider.Calls, provider.Charges, gate.Waiting, gate.Shed, gate.Expired));
        app.MapGet("/health/live", () => "alive");
        return app;
    }
}
