using ShopFlow.ServiceDefaults;
using ShopFlow.Web.Bff;

// The backend of ONE client, the web shop. The web team owns it and shapes it after its own pages. No database.
var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();
builder.AddServiceClient<OrderingClient>("ordering", call => call.AttemptTimeoutMs = 2000);   // without the order there is no page
builder.AddServiceClient<CatalogClient>("catalog", call => call.AttemptTimeoutMs = 800);      // nice to have: do not wait long
builder.AddServiceClient<InventoryClient>("inventory", call => call.AttemptTimeoutMs = 800);
builder.Services.AddTransient<OrderPageComposer>();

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
});

app.Run();
