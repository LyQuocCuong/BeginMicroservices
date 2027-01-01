using System.Diagnostics;
using Microsoft.Extensions.Http.Resilience;
using Polly;
using ShopFlow.Ordering;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddProblemDetails();
builder.Services.AddHttpClient<PaymentClient>(http => http.BaseAddress = new(builder.Configuration["Services:Payment"] ?? "http://payment"))
    .AddResilienceHandler("payment", (pipeline, context) =>
    {
        // Ordering knows that a charge has an id and may be repeated (Lab 04 and Lab 07). A proxy cannot know that.
        var retries = builder.Configuration.GetValue("PaymentCall:Retries", 2);
        pipeline.AddTimeout(TimeSpan.FromSeconds(4));                                       // all attempts together
        if (retries > 0)
            pipeline.AddRetry(new HttpRetryStrategyOptions { MaxRetryAttempts = retries, Delay = TimeSpan.FromMilliseconds(50), UseJitter = true, BackoffType = DelayBackoffType.Exponential });
        pipeline.AddTimeout(TimeSpan.FromSeconds(1));                                       // one attempt
    });

var app = builder.Build();
app.UseExceptionHandler();
app.MapGet("/health", () => "ok");

app.MapPost("/orders", async (PlaceOrder order, PaymentClient payment, HttpResponse response, CancellationToken ct) =>
{
    var id = Guid.NewGuid();
    var watch = Stopwatch.GetTimestamp();
    var paid = await payment.ChargeAsync(id, order, ct);
    // The load test reads this: how long did the call to Payment take, as Ordering sees it?
    response.Headers["Server-Timing"] = FormattableString.Invariant($"payment;dur={Stopwatch.GetElapsedTime(watch).TotalMilliseconds:0.000}");
    return paid
        ? Results.Created($"/orders/{id}", new { id, status = "paid" })
        : Results.Json(new { id, status = "payment is not available" }, statusCode: StatusCodes.Status503ServiceUnavailable);
});

app.Run();

/// <summary>For the tests: two services in one test project cannot both be called "Program".</summary>
public partial class Program;
