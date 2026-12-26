using ShopFlow.Catalog;
using ShopFlow.ServiceDefaults;

var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();
builder.AddServiceDatabase(ProductStore.Schema);
builder.Services.AddSingleton<ProductStore>();
builder.Services.AddGrpc();

var app = builder.Build();
app.UseServiceDefaults();

// REST for browsers and partners. Two ports (appsettings.json), because without TLS one port cannot speak HTTP/1.1 and HTTP/2.
app.MapGet("/products", (string? skus, ProductStore products, CancellationToken ct) =>
    products.ListAsync(skus?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), ct));
app.MapGet("/products/{sku}", async (string sku, ProductStore products, CancellationToken ct) =>
    await products.FindAsync(sku, ct) is { } product ? Results.Ok(product) : Results.NotFound());

// gRPC for our own services.
app.MapGrpcService<PriceService>();

app.Run();
