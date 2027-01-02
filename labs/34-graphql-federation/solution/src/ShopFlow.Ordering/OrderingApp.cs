using ShopFlow.Subgraph;

[assembly: HotChocolate.Module("OrderingTypes")]

namespace ShopFlow.Ordering;

public static class OrderingApp
{
    public static WebApplication Build(string[] args, Action<WebApplicationBuilder>? configure = null) => SubgraphApp.Build(
        "Ordering", args, graphQL => graphQL.AddOrderingTypes(),
        app => app.MapGet("/api/orders", async (int first, Customer customer, Database db, CancellationToken ct) =>
        {
            if (customer.Id is not { } id) return Results.Unauthorized();
            var orders = await Orders.OfCustomerAsync(id, first, db, ct);
            var lines = (await Orders.LinesAsync([.. orders.Select(order => order.Id)], db, ct)).ToLookup(line => line.OrderId);
            return Results.Ok(orders.Select(order => new { order.Id, order.PlacedAt, order.Status, lines = lines[order.Id] }));
        }),
        configure);
}
