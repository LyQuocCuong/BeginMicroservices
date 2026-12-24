using Npgsql;

namespace ShopFlow.Shop;

public sealed record StockReportLine(string Sku, long Ordered, int OnHand, int Reserved);

/// <summary>The warehouse report: best-selling products of the last 30 days, with their stock.</summary>
public sealed class StockReport(NpgsqlDataSource shopflow, Inventory inventory)
{
    /// <summary>Before: Ordering and Inventory joined in SQL. This query is why the tables could not move.</summary>
    public async Task<IReadOnlyList<StockReportLine>> WithJoinAsync(int top, CancellationToken ct)
    {
        await using var command = shopflow.CreateCommand("""
            SELECT o.sku, o.ordered, s.on_hand, s.reserved
            FROM (SELECT sku, sum(quantity) ordered FROM ordering.orders WHERE created_at > now() - interval '30 days' GROUP BY sku) o
            JOIN inventory.stock s ON s.sku = o.sku
            ORDER BY o.ordered DESC, o.sku LIMIT $1
            """);
        command.Parameters.Add(new() { Value = top });
        var lines = new List<StockReportLine>();
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct)) lines.Add(new(reader.GetString(0), reader.GetInt64(1), reader.GetInt32(2), reader.GetInt32(3)));
        return lines;
    }

    /// <summary>
    /// After: API composition. Ordering answers its half, Inventory is asked for the rest: ONE call for all SKUs, not one
    /// per line. A product Inventory does not know stays in the report with zero stock instead of disappearing.
    /// </summary>
    public async Task<IReadOnlyList<StockReportLine>> ComposedAsync(int top, CancellationToken ct)
    {
        var ordered = await TopSellersAsync(top, ct);
        var stock = (await inventory.GetManyAsync([.. ordered.Select(o => o.Sku)], ct)).ToDictionary(s => s.Sku);
        return [.. ordered.Select(o => stock.TryGetValue(o.Sku, out var s)
            ? new StockReportLine(o.Sku, o.Ordered, s.OnHand, s.Reserved)
            : new StockReportLine(o.Sku, o.Ordered, 0, 0))];
    }

    private async Task<IReadOnlyList<(string Sku, long Ordered)>> TopSellersAsync(int top, CancellationToken ct)
    {
        await using var command = shopflow.CreateCommand("""
            SELECT sku, sum(quantity) ordered FROM ordering.orders WHERE created_at > now() - interval '30 days'
            GROUP BY sku ORDER BY ordered DESC, sku LIMIT $1
            """);
        command.Parameters.Add(new() { Value = top });
        var lines = new List<(string, long)>();
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct)) lines.Add((reader.GetString(0), reader.GetInt64(1)));
        return lines;
    }
}
