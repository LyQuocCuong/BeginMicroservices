using ShopFlow.Shop;
using ShopFlow.Shop.Migration;

// dotnet run --project src/ShopFlow.Api -- --urls http://localhost:5120
// The shop. It never restarts during the migration: it reads the phase from the database.
var builder = WebApplication.CreateBuilder(args);
builder.Logging.AddFilter("Microsoft", LogLevel.Warning);
builder.Services.AddSingleton(_ => new Databases(builder.Configuration["Database:Server"] ?? Databases.DefaultServer));
builder.Services.AddSingleton(s => Inventory.Create(s.GetRequiredService<Databases>(), s.GetRequiredService<ILogger<Inventory>>()));
builder.Services.AddSingleton(s => new Orders(s.GetRequiredService<Databases>().Old, s.GetRequiredService<Inventory>()));
builder.Services.AddSingleton(s => new StockReport(s.GetRequiredService<Databases>().Old, s.GetRequiredService<Inventory>()));
var app = builder.Build();

app.MapPost("/orders", async (PlaceOrder order, Orders orders, CancellationToken ct) => await orders.PlaceAsync(order, ct) switch
{
    ReserveOutcome.Reserved => Results.Created($"/orders/{order.OrderId}", order),
    ReserveOutcome.AlreadyReserved => Results.Ok(order),
    ReserveOutcome.UnknownSku => Results.NotFound(),
    _ => Results.Conflict(),
});
app.MapGet("/stock/{sku}", async (string sku, Inventory inventory, CancellationToken ct) =>
    await inventory.GetAsync(sku, ct) is { } stock ? Results.Ok(stock) : Results.NotFound());
app.MapGet("/reports/stock", (StockReport report, CancellationToken ct) => report.ComposedAsync(20, ct));
app.MapGet("/reports/stock-join", (StockReport report, CancellationToken ct) => report.WithJoinAsync(20, ct));
app.MapGet("/health", async (Databases databases, CancellationToken ct) => (await new PhaseGate(databases.Gate).PeekAsync(ct)).ToString());
app.Run();

public partial class Program;
