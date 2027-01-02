using Microsoft.AspNetCore.Mvc;
using ShopFlow.Subgraph;

[assembly: HotChocolate.Module("CatalogTypes")]

namespace ShopFlow.Catalog;

public static class CatalogApp
{
    public static WebApplication Build(string[] args, Action<WebApplicationBuilder>? configure = null) => SubgraphApp.Build(
        "Catalog", args, graphQL => graphQL.AddCatalogTypes(),
        // The REST endpoint that the old BFF uses.
        app => app.MapGet("/api/products", ([FromQuery] int[] id, Database db, CancellationToken ct) => Products.ByIdsAsync(id, db, ct)),
        configure);
}
