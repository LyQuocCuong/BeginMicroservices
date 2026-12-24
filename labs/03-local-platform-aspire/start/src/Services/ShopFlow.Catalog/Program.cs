using ShopFlow.Catalog;
using ShopFlow.ServiceDefaults;

var builder = WebApplication.CreateBuilder(args);
// TODO Lab 03 (3): three teams, three dialects. Move Catalog, Inventory and Ordering onto the service standard
//   (AddServiceDefaults / UseServiceDefaults) and delete the home-made health endpoints and Console.WriteLine calls.
builder.AddServiceDatabase(ProductStore.Schema);
builder.Services.AddSingleton<ProductStore>();

var app = builder.Build();
app.MapGet("/healthz", () => "OK");   // always OK, also when the database is gone
app.Use(async (http, next) =>
{
    Console.WriteLine($"{DateTime.Now} catalog got {http.Request.Path}");
    await next();
});

app.MapGet("/products", (ProductStore products, CancellationToken ct) => products.ListAsync(ct));
app.MapGet("/products/{sku}", async (string sku, ProductStore products, CancellationToken ct) =>
    await products.FindAsync(sku, ct) is { } product ? Results.Ok(product) : Results.NotFound());

app.Run();
