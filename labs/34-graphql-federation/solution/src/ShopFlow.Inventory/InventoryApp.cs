using Microsoft.AspNetCore.Mvc;
using ShopFlow.Subgraph;

[assembly: HotChocolate.Module("InventoryTypes")]

namespace ShopFlow.Inventory;

public sealed record Stock(int ProductId, int Available);

public static class InventoryApp
{
    public static WebApplication Build(string[] args, Action<WebApplicationBuilder>? configure = null) => SubgraphApp.Build(
        "Inventory", args, graphQL => graphQL.AddInventoryTypes(),
        app => app.MapGet("/api/stock", ([FromQuery] int[] id, Database db, CancellationToken ct) => StockOfAsync(id, db, ct)),
        configure);

    public static Task<List<Stock>> StockOfAsync(IReadOnlyList<int> ids, Database db, CancellationToken ct) =>
        db.QueryAsync("SELECT product_id, available FROM stock WHERE product_id = ANY($1)", row => new Stock(row.GetInt32(0), row.GetInt32(1)), ct, ids.ToArray());
}
