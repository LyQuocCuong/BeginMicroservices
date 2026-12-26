using System.Security.Claims;
using ShopFlow.Access;
using ShopFlow.Ordering;

// Knows the orders. Does not know who works where: it asks.
var builder = WebApplication.CreateBuilder(args);
builder.AddAccess();
builder.Services.AddNpgsqlDataSource(builder.Configuration.GetConnectionString("Database")!);
builder.Services.AddSingleton<OrderBook>();

var app = builder.Build();
await app.Services.GetRequiredService<OrderBook>().CreateAsync();
app.UseExceptionHandler();
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/health", () => "ok").AllowAnonymous();

// Who may not see an order gets the same answer as for an order that does not exist. A 403 would give away that it does.
app.MapGet("/orders/{id:long}", async (long id, ClaimsPrincipal user, OrderBook book, Decisions decisions, CancellationToken ct) =>
    await book.FindAsync(id, ct) is { } order && await decisions.CanAsync(user.AccessId(), "can_view", order.AccessId, Freshness.Recent, ct, order.Facts)
        ? Results.Ok(order) : Results.NotFound());

app.MapPost("/orders/{id:long}/cancel", async (long id, ClaimsPrincipal user, OrderBook book, Decisions decisions, ILogger<Program> log, CancellationToken ct) =>
{
    if (await book.FindAsync(id, ct) is not { } order) return Results.NotFound();
    if (!await decisions.CanAsync(user.AccessId(), "can_cancel", order.AccessId, Freshness.Now, ct, order.Facts))
        return await decisions.CanAsync(user.AccessId(), "can_view", order.AccessId, Freshness.Now, ct, order.Facts) ? Results.Problem(statusCode: 403, title: "You may see this order, but not cancel it") : Results.NotFound();
    await book.CancelAsync(id, ct);
    log.LogInformation("Order {OrderId} cancelled by {User}", id, user.AccessId());
    return Results.NoContent();
});

// First the places, then the orders: the database can filter, sort and page, OpenFGA cannot.
app.MapGet("/orders", async (long? before, int? take, ClaimsPrincipal user, OrderBook book, Decisions decisions, CancellationToken ct) =>
{
    // TODO Lab 17 (3): everybody sees all warehouses. Ask for the warehouses and the dealers with can_view_orders (WhichAsync), and filter by both.
    string[] warehouses = ["warehouse:hanoi", "warehouse:haiphong", "warehouse:danang", "warehouse:saigon", "warehouse:cantho"], dealers = [];
    return await book.PageAsync(warehouses, dealers, before ?? long.MaxValue, Math.Clamp(take ?? 20, 1, 100), ct);
});

app.Run();
