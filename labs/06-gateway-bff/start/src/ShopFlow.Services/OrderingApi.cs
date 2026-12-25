namespace ShopFlow.Services;

public sealed record OrderLine(string Sku, int Quantity, decimal UnitPrice);
public sealed record Order(int Id, string Status, IReadOnlyList<OrderLine> Lines, decimal Total, decimal ShippingFee);

public static class OrderingApi
{
    public static void Map(WebApplication app) =>
        app.MapGet("/orders/{id:int}", async (int id, OrderDatabase database, CancellationToken ct) =>
            await database.FindAsync(id, ct) is { } order ? Results.Ok(order) : Results.NotFound());
}

public static class ShippingFee
{
    // TODO Lab 06 (5): Marketing's rule "free shipping from 500,000" sits in the gateway (FreeShippingRule.cs), so only callers
    // that pass there get it. Move the rule here, then delete the file and its line in GatewayApp.
    public static decimal For(decimal total) => 30_000m;
}

/// <summary>
/// Stands in for a database with a small connection pool. A query occupies one connection for a while; when all are busy
/// the next query waits. That queue is what a noisy partner fills up for everybody else.
/// </summary>
public sealed class OrderDatabase(IConfiguration configuration)
{
    private readonly SemaphoreSlim _connections = new(configuration.GetValue("Database:Connections", 8));
    private readonly TimeSpan _queryTime = TimeSpan.FromMilliseconds(configuration.GetValue("Database:QueryMs", 20));

    public async Task<Order?> FindAsync(int id, CancellationToken ct)
    {
        await _connections.WaitAsync(ct);
        try { await Task.Delay(_queryTime, ct); }
        finally { _connections.Release(); }
        return id is >= 1 and <= 1000 ? Build(id) : null;
    }

    private static Order Build(int id)
    {
        var lines = Enumerable.Range(0, id % 3 + 1)
            .Select(i => new OrderLine($"SKU-{(id * 7 + i) % 200 + 1:000}", i + 1, 100_000m + (id + i) % 5 * 50_000m)).ToArray();
        var total = lines.Sum(line => line.Quantity * line.UnitPrice);
        return new(id, id % 4 == 0 ? "Placed" : "Shipped", lines, total, ShippingFee.For(total));
    }
}
