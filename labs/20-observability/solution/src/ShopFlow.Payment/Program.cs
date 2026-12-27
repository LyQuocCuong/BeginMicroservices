using ShopFlow.Messaging;
using ShopFlow.Payment;
using ShopFlow.Telemetry;

var builder = WebApplication.CreateBuilder(args);
builder.AddTelemetry("payment");
builder.Services.AddSingleton(builder.Configuration.GetSection("Kafka").Get<KafkaSettings>() ?? new());
builder.Services.AddSingleton(builder.Configuration.GetSection("Payment").Get<PaymentSettings>() ?? new());
builder.Services.AddHttpClient("bank", http => http.BaseAddress = new Uri(builder.Configuration["Bank:Url"]!));
builder.Services.AddSingleton(services => new Bank(services.GetRequiredService<IHttpClientFactory>().CreateClient("bank")));
builder.Services.AddSingleton<Producer>();
builder.Services.AddHostedService<TopicSetup>();
builder.Services.AddHostedService<ChargeOrders>();

var app = builder.Build();

// Somebody else's system. What it does depends on how the customer pays:
app.MapPost("/fake-bank/charges", async (Charge charge) =>
{
    await Task.Delay(Random.Shared.Next(20, 60));
    return charge.Method switch
    {
        "wallet" => Results.Ok(new BankAnswer("requires_review")),     // new since Friday. It was in their newsletter.
        "gift-card" => Results.Json(new BankAnswer("error", $"no gift card for {charge.Email}"), statusCode: 500),
        _ => Results.Ok(new BankAnswer(charge.Amount > 1000 ? "declined" : "succeeded")),
    };
}).DisableHttpMetrics();                                            // its errors are not errors of Payment
app.MapGet("/health", () => "ok");
app.Run();

public sealed class PaymentApp;
