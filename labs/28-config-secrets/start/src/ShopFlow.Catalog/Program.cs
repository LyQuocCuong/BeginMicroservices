using ShopFlow.Database;

var builder = WebApplication.CreateSlimBuilder(args);
builder.Services.AddShopDatabase(builder.Configuration, "catalog");

var app = builder.Build();
app.MapGet("/health/ready", async (RotatingDatabase database, CancellationToken ct) =>
{
    await using var command = database.Current.CreateCommand("SELECT 1");
    await command.ExecuteScalarAsync(ct);
    return "ok";
});
app.MapGet("/products", async (RotatingDatabase database, CancellationToken ct) =>
{
    await using var command = database.Current.CreateCommand("SELECT name, price FROM catalog.products ORDER BY name");
    await using var reader = await command.ExecuteReaderAsync(ct);
    var products = new List<Product>();
    while (await reader.ReadAsync(ct)) products.Add(new(reader.GetString(0), reader.GetInt32(1)));
    return products;
});
app.Run();

public sealed record Product(string Name, int Price);
