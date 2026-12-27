using Npgsql;

namespace ShopFlow.Shop.Releases;

/// <summary>Release "coral": the page shows how many we have in each warehouse.</summary>
public sealed class Stock(NpgsqlDataSource db) : IPageExtra
{
    public async Task<string> RenderAsync(Product product, CancellationToken ct)
    {
        var connection = await db.OpenConnectionAsync(ct);
        var command = new NpgsqlCommand("SELECT warehouse, quantity FROM stock WHERE product_id = $1", connection) { Parameters = { new() { Value = product.Id } } };
        var row = await command.ExecuteReaderAsync(ct);
        if (!await row.ReadAsync(ct)) return "<p>Not sold any more</p>";

        var html = "<ul>";
        do html += $"<li>{row.GetString(0)}: {row.GetInt32(1)}</li>"; while (await row.ReadAsync(ct));
        await row.DisposeAsync();
        await connection.DisposeAsync();
        return html + "</ul>";
    }
}
