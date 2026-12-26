using System.Text.Json;
using Polly.Timeout;
using ShopFlow.ServiceDefaults;

namespace ShopFlow.Web.Bff;

/// <param name="Available">Pieces in stock now, for the "buy again" button. Null: we do not know.</param>
public sealed record PageLine(string Sku, string? Name, int Quantity, decimal UnitPrice, int? Available);

/// <summary>What the page could not get. The browser shows "stock is temporarily unavailable" instead of guessing.</summary>
public sealed record MissingSection(string Section, string Reason);

public sealed record OrderPage(
    Guid Id, string Status, decimal Total, DateTimeOffset PlacedAt, IReadOnlyList<PageLine> Lines, IReadOnlyList<MissingSection> Missing);

/// <summary>
/// The order itself is required. Product names and stock are optional: a failure becomes an entry in
/// <see cref="OrderPage.Missing"/> instead of an error page (Lab 06).
/// </summary>
public sealed class OrderPageComposer(OrderingClient ordering, CatalogClient catalog, InventoryClient inventory, ILogger<OrderPageComposer> log)
{
    public async Task<OrderPage?> ComposeAsync(Guid id, CancellationToken ct)
    {
        if (await ordering.FindAsync(id, ct) is not { } order) return null;

        var skus = string.Join(',', order.Lines.Select(line => Uri.EscapeDataString(line.Sku)));
        var productsTask = OptionalAsync("products", () => catalog.GetAsync(skus, ct), ct);
        var stockTask = OptionalAsync("stock", () => inventory.GetAsync(skus, ct), ct);
        var (products, stock) = (await productsTask, await stockTask);

        var names = (products.Value ?? []).ToDictionary(p => p.Sku, p => p.Name);
        var available = (stock.Value ?? []).ToDictionary(s => s.Sku, s => (int?)s.Available);
        return new OrderPage(order.Id, order.Status, order.Total, order.PlacedAt,
            [.. order.Lines.Select(line => new PageLine(
                line.Sku, names.GetValueOrDefault(line.Sku), line.Quantity, line.UnitPrice, available.GetValueOrDefault(line.Sku)))],
            [.. new[] { products.Missing, stock.Missing }.OfType<MissingSection>()]);
    }

    private async Task<(T? Value, MissingSection? Missing)> OptionalAsync<T>(string section, Func<Task<T>> load, CancellationToken ct) where T : class
    {
        try { return (await load(), null); }
        catch (Exception e) when (e.IsUnavailable(ct) || e is JsonException)
        {
            var reason = e is TimeoutRejectedException ? "timeout" : "error";
            log.LogWarning("Order page without {Section}: {Reason}", section, reason);
            return (null, new(section, reason));
        }
    }
}
