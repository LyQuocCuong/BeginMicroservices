using System.Net.Http.Json;
using ShopFlow.Contracts.Catalog.V1;

namespace ShopFlow.Cart;

public sealed record CartPrice(string Sku, decimal Price, string Currency);

/// <summary>Six ways to get the prices of one cart. They return the same thing; only the way there differs.</summary>
public sealed class CartPrices(HttpClient rest, CatalogPrices.CatalogPricesClient grpc, TimeSpan timeLimit)
{
    private sealed record Batch(CartPrice[] Prices, string[] UnknownSkus);

    // --- REST ---

    /// <summary>The ticket: a foreach with an await in it.</summary>
    public async Task<IReadOnlyList<CartPrice>> RestOneByOneAsync(IReadOnlyList<string> skus, CancellationToken ct)
    {
        var prices = new List<CartPrice>(skus.Count);
        foreach (var sku in skus) prices.Add((await rest.GetFromJsonAsync<CartPrice>($"/prices/{sku}", ct))!);
        return prices;
    }

    public async Task<IReadOnlyList<CartPrice>> RestParallelAsync(IReadOnlyList<string> skus, CancellationToken ct) =>
        (await Task.WhenAll(skus.Select(sku => rest.GetFromJsonAsync<CartPrice>($"/prices/{sku}", ct))))!;

    public async Task<IReadOnlyList<CartPrice>> RestBatchAsync(IReadOnlyList<string> skus, CancellationToken ct)
    {
        using var response = await rest.PostAsJsonAsync("/prices/batch", new { skus }, ct);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<Batch>(ct))!.Prices;
    }

    // --- gRPC ---

    public async Task<IReadOnlyList<CartPrice>> GrpcOneByOneAsync(IReadOnlyList<string> skus, CancellationToken ct)
    {
        var prices = new List<CartPrice>(skus.Count);
        foreach (var sku in skus)
            prices.Add(ToCartPrice(await grpc.GetPriceAsync(new GetPriceRequest { Sku = sku }, deadline: Deadline(), cancellationToken: ct)));
        return prices;
    }

    public async Task<IReadOnlyList<CartPrice>> GrpcParallelAsync(IReadOnlyList<string> skus, CancellationToken ct)
    {
        var deadline = Deadline();
        var prices = await Task.WhenAll(skus.Select(sku =>
            grpc.GetPriceAsync(new GetPriceRequest { Sku = sku }, deadline: deadline, cancellationToken: ct).ResponseAsync));
        return [.. prices.Select(ToCartPrice)];
    }

    /// <summary>One call for the whole cart. SKUs that Catalog does not know are left out.</summary>
    public async Task<IReadOnlyList<CartPrice>> GrpcBatchAsync(IReadOnlyList<string> skus, CancellationToken ct)
    {
        var response = await grpc.GetPricesAsync(new GetPricesRequest { Skus = { skus } }, deadline: Deadline(), cancellationToken: ct);
        return [.. response.Prices.Select(ToCartPrice)];
    }

    /// <summary>gRPC has NO default time limit. A deadline is a moment in UTC, not a duration.</summary>
    private DateTime Deadline() => DateTime.UtcNow + timeLimit;

    private static CartPrice ToCartPrice(Price p) => p.HasPriceCents
        ? new(p.Sku, p.PriceCents / 100m, p.Currency)
        : throw new InvalidOperationException($"Catalog sent no price for {p.Sku}");   // never sell for 0 by accident
}
