using System.Text.Json;

namespace ShopFlow.Web.Bff;

public sealed record PageLine(string Sku, int Quantity, decimal UnitPrice, string? Name, string? ImageUrl);

/// <summary>What the page could not get. The browser shows "tracking is temporarily unavailable" instead of guessing.</summary>
public sealed record MissingSection(string Section, string Reason);

public sealed record OrderPage(
    int Id, string Status, decimal Total, decimal ShippingFee,
    IReadOnlyList<PageLine> Lines, ShipmentDto? Shipment, IReadOnlyList<MissingSection> Missing)
{
    public bool IsComplete => Missing.Count == 0;
}

public sealed record PageBudget(TimeSpan Order, TimeSpan Section);

public sealed class OrderUnavailableException(Exception inner) : Exception("Ordering did not answer", inner);

/// <summary>
/// The order itself is required. Product names and tracking are optional: each gets its own deadline, and a failure
/// becomes an entry in <see cref="OrderPage.Missing"/> instead of an error page.
/// </summary>
public sealed class OrderPageComposer(
    OrderingClient ordering, CatalogClient catalog, ShippingClient shipping, PageBudget budget, ILogger<OrderPageComposer> log)
{
    public async Task<OrderPage?> ComposeAsync(int id, CancellationToken ct)
    {
        if (await RequiredOrderAsync(id, ct) is not { } order) return null;

        // TODO Lab 06 (4): names and tracking are nice to have, yet one broken service here takes the whole page down.
        // Load both through OptionalAsync, hand its MissingSection on to the page (last argument), and let Shipping start
        // together with Ordering: it needs only the order id.
        var products = await catalog.GetAsync(order.Lines.Select(line => line.Sku), ct);
        var tracking = await shipping.FindAsync(id, ct);

        var bySku = (products ?? []).ToDictionary(product => product.Sku);
        return new OrderPage(order.Id, order.Status, order.Total, order.ShippingFee,
            [.. order.Lines.Select(line => new PageLine(line.Sku, line.Quantity, line.UnitPrice,
                bySku.GetValueOrDefault(line.Sku)?.Name, bySku.GetValueOrDefault(line.Sku)?.ImageUrl))],
            tracking,
            []);
    }

    private async Task<OrderDto?> RequiredOrderAsync(int id, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(budget.Order);
        try { return await ordering.FindAsync(id, deadline.Token); }
        catch (Exception e) when (IsServiceProblem(e, ct)) { throw new OrderUnavailableException(e); }
    }

    private async Task<(T? Value, MissingSection? Missing)> OptionalAsync<T>(
        string section, Func<CancellationToken, Task<T?>> load, CancellationToken ct) where T : class
    {
        // TODO Lab 06 (4): give the call budget.Section to answer (RequiredOrderAsync shows how). When IsServiceProblem says it
        // is the service that failed, return no value and a MissingSection: "timeout" when it was too slow, "error" otherwise.
        return (await load(ct), null);
    }

    // The customer closing the tab also cancels, but that is not a problem of the service: let it end the request.
    private static bool IsServiceProblem(Exception e, CancellationToken customer) =>
        e is HttpRequestException or JsonException || (e is OperationCanceledException && !customer.IsCancellationRequested);
}
