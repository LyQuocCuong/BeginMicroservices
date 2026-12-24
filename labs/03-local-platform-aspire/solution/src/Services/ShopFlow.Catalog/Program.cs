using ShopFlow.Catalog;
using ShopFlow.ServiceDefaults;

var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();
builder.AddServiceDatabase(ProductStore.Schema);
builder.Services.AddSingleton<ProductStore>();

var app = builder.Build();
app.UseServiceDefaults();

app.MapGet("/products", (ProductStore products, CancellationToken ct) => products.ListAsync(ct));
app.MapGet("/products/{sku}", async (string sku, ProductStore products, CancellationToken ct) =>
    await products.FindAsync(sku, ct) is { } product ? Results.Ok(product) : Results.NotFound());

app.Run();
