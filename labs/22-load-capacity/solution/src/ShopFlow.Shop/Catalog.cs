using System.Security.Cryptography;
using System.Text;
using Npgsql;

namespace ShopFlow.Shop;

public sealed record CartLine(Guid Visit, int ProductId);

public sealed class Catalog(NpgsqlDataSource db)
{
    public async Task<IResult> PageAsync(int page, CancellationToken ct)
    {
        var html = new StringBuilder("<ul>");
        await using (var command = db.CreateCommand("SELECT id, name, price FROM products ORDER BY id LIMIT 20 OFFSET $1"))
        {
            command.Parameters.Add(new() { Value = page % 10 * 20 });
            await using var row = await command.ExecuteReaderAsync(ct);
            while (await row.ReadAsync(ct)) html.Append($"<li><a href=\"/products/{row.GetInt32(0)}\">{row.GetString(1)}</a> {row.GetDecimal(2)}</li>");
        }
        Render();
        return Results.Content(html.Append("</ul>").ToString(), "text/html");
    }

    public async Task<string?> ProductAsync(int id, CancellationToken ct)
    {
        string? html = null;
        await using (var command = db.CreateCommand("SELECT name, price FROM products WHERE id = $1"))
        {
            command.Parameters.Add(new() { Value = id });
            await using var row = await command.ExecuteReaderAsync(ct);
            if (await row.ReadAsync(ct)) html = $"<h1>{row.GetString(0)}</h1><p>{row.GetDecimal(1)}</p>";
        }
        Render();
        return html;
    }

    public async Task AddToCartAsync(CartLine line, CancellationToken ct)
    {
        await using var command = db.CreateCommand("INSERT INTO cart_lines (visit, product_id) VALUES ($1, $2)");
        command.Parameters.Add(new() { Value = line.Visit });
        command.Parameters.Add(new() { Value = line.ProductId });
        await command.ExecuteNonQueryAsync(ct);
    }

    /// <summary>
    /// Stands for what a real page costs and this one does not: price rules, recommendations, templates.
    /// Always the same amount of work (not of time), so a machine that is too busy really takes longer.
    /// </summary>
    private static void Render() => Rfc2898DeriveBytes.Pbkdf2("page"u8, "shopflow"u8, 10_000, HashAlgorithmName.SHA256, 32);
}
