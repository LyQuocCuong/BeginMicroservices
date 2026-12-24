using ShopFlow.Inventory;
using ShopFlow.ServiceDefaults;

var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDatabase(StockStore.Schema);
builder.Services.AddSingleton<StockStore>();

var app = builder.Build();
app.MapGet("/ping", () => new { pong = DateTime.UtcNow });   // TODO Lab 03 (3)

app.MapGet("/stock/{sku}", async (string sku, StockStore stock, CancellationToken ct) =>
    await stock.AvailableAsync(sku, ct) is { } available ? Results.Ok(new { sku, available }) : Results.NotFound());

// PUT with the order's id: asking twice reserves once.
app.MapPut("/reservations/{orderId:guid}", async (Guid orderId, Reservation request, StockStore stock, CancellationToken ct) =>
    await stock.ReserveAsync(orderId, request, ct) ? Results.NoContent() : Results.Conflict());
app.MapDelete("/reservations/{orderId:guid}", async (Guid orderId, StockStore stock, CancellationToken ct) =>
{
    await stock.ReleaseAsync(orderId, ct);
    return Results.NoContent();
});

app.Run();
