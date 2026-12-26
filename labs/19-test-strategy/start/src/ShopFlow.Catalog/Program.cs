var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();
Dictionary<string, Product> products = new[]
{
    new Product("TEA-01", "Oolong tea 500 g", 185_000, "VND"), new Product("CUP-07", "Ceramic cup", 65_000, "VND"), new Product("POT-03", "Clay pot", 4_200_000, "VND")
}.ToDictionary(p => p.Sku);

app.MapGet("/health", () => "ok");
app.MapGet("/products/{sku}", (string sku) => products.TryGetValue(sku, out var product) ? Results.Ok(product) : Results.NotFound());
app.Run();

/// <param name="UnitPrice">Was called Price until version 2 of this service.</param>
public sealed record Product(string Sku, string Name, decimal UnitPrice, string Currency);

namespace ShopFlow.Catalog { public sealed class CatalogApp; }
