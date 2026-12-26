using Npgsql;
using ShopFlow.Cdc;
using ShopFlow.Ordering;

var builder = WebApplication.CreateBuilder(args);
var settings = builder.Configuration;
var db = NpgsqlDataSource.Create(settings["Database"] ?? "Host=localhost;Port=21100;Database=ordering;Username=postgres;Password=shopflow");
var kafka = settings["Kafka"] ?? "localhost:21101";
builder.Services.AddSingleton(db).AddSingleton<OrderStore>();
if (settings["Urls"] is null) builder.WebHost.UseUrls("http://localhost:5210");

var app = builder.Build();
await OrderingDatabase.CreateAsync(db);

app.MapPost("/orders", async (NewOrder order, OrderStore orders, CancellationToken ct) =>
    Results.Ok(await orders.PlaceAsync($"SO-{Guid.NewGuid():N}"[..15], order.Customer, order.Country, order.Amount, ct)));
app.MapPost("/orders/{id}/pay", (string id, OrderStore orders, CancellationToken ct) => orders.PayAsync(id, ct));

// The old way: --Relay=00:00:01. Leave it out and Ordering no longer knows that Kafka exists.
if (settings.GetValue<TimeSpan?>("Relay") is { } interval)
{
    await Topics.CreateAsync(kafka, Topics.Orders);
    _ = new PollingRelay(db, kafka).RunAsync(interval, app.Lifetime.ApplicationStopping);
    app.Logger.LogInformation("Polling relay asks the outbox every {Interval}", interval);
}
app.Run();

public sealed record NewOrder(string Customer, string Country, decimal Amount);
