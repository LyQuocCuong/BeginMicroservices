namespace ShopFlow.Web.Bff;

public sealed record HistoryLine(string Sku, string? Name, int Quantity, decimal UnitPrice);
public sealed record HistoryOrder(Guid Id, string Status, decimal Total, DateTimeOffset PlacedAt, IReadOnlyList<HistoryLine> Lines);

/// <param name="Behind">The order the customer has just placed is not in the list yet: "your new order will appear in a moment".</param>
public sealed record HistoryPage(bool Behind, IReadOnlyList<HistoryOrder> Orders, IReadOnlyList<MissingSection> Missing);

/// <summary>All orders of a customer with ONE call, from the read model (Lab 12). The names are today's names, from the Catalog.</summary>
public sealed class HistoryPageComposer(OrderHistoryClient history, CatalogClient catalog, ILogger<HistoryPageComposer> log)
{
    public async Task<HistoryPage> ComposeAsync(string customerId, Guid? orderId, int? version, CancellationToken ct)
    {
        var found = await history.GetAsync(customerId, orderId, version, ct);
        if (found.Orders.Count == 0) return new HistoryPage(found.Behind, [], []);

        var skus = string.Join(',', found.Orders.SelectMany(o => o.Lines).Select(l => Uri.EscapeDataString(l.Sku)).Distinct().Order());
        var (products, missing) = await log.OptionalAsync("products", () => catalog.GetAsync(skus, ct), ct);
        var names = (products ?? []).ToDictionary(p => p.Sku, p => p.Name);
        return new HistoryPage(found.Behind,
            [.. found.Orders.Select(o => new HistoryOrder(o.OrderId, o.Status, o.Total, o.PlacedAt,
                [.. o.Lines.Select(l => new HistoryLine(l.Sku, names.GetValueOrDefault(l.Sku), l.Quantity, l.UnitPrice))]))],
            missing is null ? [] : [missing]);
    }
}
