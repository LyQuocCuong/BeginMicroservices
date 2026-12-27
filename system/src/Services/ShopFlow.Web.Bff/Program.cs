using ShopFlow.ServiceDefaults;
using ShopFlow.ServiceDefaults.Identity;
using ShopFlow.Web.Bff;

// The backend of ONE client, the web shop. The web team owns it and shapes it after its own pages. No database.
var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();
builder.AddServiceAuthentication("web-bff");
builder.AddServiceClient<OrderingClient>("ordering", CallAs.TheUser("orders.read"), call => call.AttemptTimeoutMs = 2000);   // without the order there is no page
builder.AddServiceClient<CatalogClient>("catalog", CallAs.Nobody, call => call.AttemptTimeoutMs = 800);      // nice to have: do not wait long
builder.AddServiceClient<InventoryClient>("inventory", CallAs.Ourselves("stock.read"), call => call.AttemptTimeoutMs = 800);
builder.AddServiceClient<OrderHistoryClient>("order-history", CallAs.TheUser("history.read"), call => call.AttemptTimeoutMs = 1500);   // it may wait 500 ms for a new order
builder.Services.AddTransient<OrderPageComposer>();
builder.Services.AddTransient<HistoryPageComposer>();

var app = builder.Build();
app.UseServiceDefaults();

app.MapGet("/web/orders/{id:guid}", async (Guid id, OrderPageComposer composer, HttpResponse response, CancellationToken ct) =>
{
    try
    {
        if (await composer.ComposeAsync(id, ct) is not { } page) return Results.NotFound();
        // A page with holes must not be cached and shown long after the service has recovered.
        if (page.Missing.Count > 0) response.Headers.CacheControl = "no-store";
        return Results.Ok(page);
    }
    catch (Exception ex) when (ex.IsUnavailable(ct))
    {
        return Results.Problem("The order cannot be shown right now.", statusCode: 503);
    }
}).RequireScope("pages.read");

// After "place order" the browser sends the id and version it got: ?orderId=...&version=1.
app.MapGet("/web/my/orders", async (
    Guid? orderId, int? version, HistoryPageComposer composer, HttpResponse response, CancellationToken ct) =>
{
    try
    {
        var page = await composer.ComposeAsync(orderId, version, ct);
        if (page.Behind || page.Missing.Count > 0) response.Headers.CacheControl = "no-store";
        return Results.Ok(page);
    }
    // Only this page is gone: a single order still comes from Ordering. We do not ask Ordering for the list, it has no index for it.
    catch (Exception ex) when (ex.IsUnavailable(ct))
    {
        response.Headers.RetryAfter = "5";
        return Results.Problem("The order history cannot be shown right now. Your orders are safe.", statusCode: 503);
    }
}).RequireScope("pages.read");

app.Run();
