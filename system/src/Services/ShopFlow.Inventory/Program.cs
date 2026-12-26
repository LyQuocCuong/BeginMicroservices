using ShopFlow.Inventory;
using ShopFlow.Messaging;
using ShopFlow.ServiceDefaults;

var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();
builder.AddServiceDatabase(StockStore.Schema);
builder.AddServiceMessaging("inventory", messaging =>
    messaging.SubscribeTo<OrderCancelledHandler>("shopflow.orders", queue: "inventory.orders", "order.cancelled"));
builder.Services.AddSingleton<StockStore>();

var app = builder.Build();
app.UseServiceDefaults();

app.MapGet("/stock", (string skus, StockStore stock, CancellationToken ct) => stock.LevelsAsync(skus.Split(','), ct));

// PUT with the order's id: asking twice reserves once.
app.MapPut("/reservations/{orderId:guid}", async (Guid orderId, Reservation request, StockStore stock, CancellationToken ct) =>
    await stock.ReserveAsync(orderId, request.Lines, ct) ? Results.NoContent() : Results.Conflict());
app.MapDelete("/reservations/{orderId:guid}", async (Guid orderId, StockStore stock, CancellationToken ct) =>
{
    await stock.ReleaseAsync(orderId, ct);
    return Results.NoContent();
});

app.Run();
