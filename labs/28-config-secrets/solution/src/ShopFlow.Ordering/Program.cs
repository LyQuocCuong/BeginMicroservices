using ShopFlow.Database;

var builder = WebApplication.CreateSlimBuilder(args);
builder.Services.AddShopDatabase(builder.Configuration, "ordering");

var app = builder.Build();
app.MapGet("/health/ready", async (RotatingDatabase database, CancellationToken ct) =>
{
    await using var command = database.Current.CreateCommand("SELECT 1");
    await command.ExecuteScalarAsync(ct);
    return "ok";
});
app.MapPost("/orders", async (NewOrder order, RotatingDatabase database, CancellationToken ct) =>
{
    var id = Guid.CreateVersion7();
    await using var command = database.Current.CreateCommand("INSERT INTO ordering.orders (id, product, email) VALUES ($1, $2, $3)");
    command.Parameters.Add(new() { Value = id });
    command.Parameters.Add(new() { Value = order.Product });
    command.Parameters.Add(new() { Value = order.Email });
    await command.ExecuteNonQueryAsync(ct);
    return Results.Created($"/orders/{id}", new { id });
});
app.Run();

public sealed record NewOrder(string Product, string Email);
