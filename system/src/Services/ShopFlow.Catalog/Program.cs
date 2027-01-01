using ShopFlow.Catalog;
using ShopFlow.Catalog.Caching;
using ShopFlow.ServiceDefaults;
using ShopFlow.ServiceDefaults.Identity;

var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();
builder.AddServiceAuthentication("catalog");
builder.AddServiceDatabase(ProductStore.Schema);
builder.AddPageCache();
builder.Services.AddSingleton<ProductStore>();
builder.Services.AddSingleton<ProductPages>();
builder.Services.AddSingleton<PriceChanges>();
builder.Services.AddHostedService(services => services.GetRequiredService<PriceChanges>());
builder.Services.AddGrpc();

builder.AddWarmUp((services, ct) => services.GetRequiredService<ProductStore>().ListAsync(["warm-up"], ct));

var app = builder.Build();
app.UseServiceDefaults();

// REST for browsers and partners, from the cache. Two ports (appsettings.json), because without TLS one port cannot speak HTTP/1.1 and HTTP/2.
var pages = app.MapGroup("/products").AllowAnonymous().AddEndpointFilter(async (call, next) =>
{
    try { return await next(call); }
    catch (DatabaseBusyException)   // busy, not broken: say so in a way that clients, proxies and CDNs understand
    {
        call.HttpContext.Response.Headers.RetryAfter = "2";
        return Results.Problem("Too many requests for pages that are not in the cache.", statusCode: 503);
    }
});
pages.MapGet("", async (string? skus, ProductPages products, CancellationToken ct) =>
{
    if (skus is null) return Results.Ok(await products.ListAsync(ct));
    var wanted = skus.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    return wanted.Length > PriceService.MaxBatch
        ? Results.Problem($"At most {PriceService.MaxBatch} SKUs per call", statusCode: 400)
        : Results.Ok(await products.ListAsync(wanted, ct));
});
pages.MapGet("/{sku}", async (string sku, ProductPages products, CancellationToken ct) =>
    await products.FindAsync(sku, ct) is { } product ? Results.Ok(product) : Results.NotFound());

// For the back office. Two locks: the gateway routes only GET to Catalog, and the person needs the role.
app.MapPut("/products/{sku}/price", async (string sku, NewPrice body, PriceChanges prices, CancellationToken ct) => body.Price < 0
    ? Results.Problem("A price cannot be negative", statusCode: 400)
    : await prices.ChangeAsync(sku, body.Price, ct) ? Results.NoContent() : Results.NotFound())
    .RequireScope("prices.write").RequireUserRole("price-manager");

// gRPC for our own services, from the database. Open: these are the prices everybody reads on the web site.
app.MapGrpcService<PriceService>().AllowAnonymous();

app.Run();

public sealed record NewPrice(decimal Price);
