using System.Net;
using Grpc.Core;
using Grpc.Net.Client.Configuration;
using ShopFlow.Contracts.Catalog.V1;
using ShopFlow.ServiceDefaults;

namespace ShopFlow.Ordering;

/// <summary>Prices of a whole order in one gRPC call.</summary>
public sealed class PriceClient(CatalogPrices.CatalogPricesClient catalog)
{
    private static readonly TimeSpan TimeLimit = TimeSpan.FromSeconds(1);

    /// <summary>gRPC brings its own retry, so it does not use AddServiceClient. All attempts share the ONE deadline of the call.</summary>
    public static readonly ServiceConfig Retries = new()
    {
        MethodConfigs =
        {
            new MethodConfig
            {
                Names = { MethodName.Default },
                RetryPolicy = new RetryPolicy
                {
                    MaxAttempts = 3, InitialBackoff = TimeSpan.FromMilliseconds(50), MaxBackoff = TimeSpan.FromMilliseconds(200),
                    BackoffMultiplier = 2,
                    // Internal: when a pod of Catalog leaves, HttpClient may send a call again on a new connection, but without its content.
                    // Catalog answers "Incomplete message". Asking for a price changes nothing, so it may be asked again.
                    RetryableStatusCodes = { StatusCode.Unavailable, StatusCode.Internal },
                },
            },
        },
        RetryThrottling = new RetryThrottlingPolicy { MaxTokens = 10, TokenRatio = 0.1 },   // the retry budget of gRPC
    };

    public async Task<(IReadOnlyList<OrderLine> Lines, IReadOnlyList<string> Unknown)> QuoteAsync(IReadOnlyList<PlaceOrderLine> lines, CancellationToken ct)
    {
        // gRPC has NO time limit by default. A deadline is a moment, and it travels with the call.
        var reply = await catalog.GetPricesAsync(new GetPricesRequest { Skus = { lines.Select(l => l.Sku) } },
            deadline: DateTime.UtcNow + RequestBudget.ForAttempt(TimeLimit), cancellationToken: ct);

        var prices = reply.Prices.ToDictionary(p => p.Sku, p => p.HasAmount
            ? (decimal)p.Amount
            : throw new InvalidOperationException($"Catalog sent no price for {p.Sku}"));   // never sell for 0 by accident
        return ([.. lines.Where(l => prices.ContainsKey(l.Sku)).Select(l => new OrderLine(l.Sku, l.Quantity, prices[l.Sku]))], reply.UnknownSkus);
    }
}

public sealed class InventoryClient(HttpClient http)
{
    /// <summary>False: Inventory answered "no". Exception: Inventory did not answer, the stock may or may not be reserved.</summary>
    public async Task<bool> ReserveAsync(Guid orderId, IReadOnlyList<PlaceOrderLine> lines, CancellationToken ct)
    {
        using var response = await http.PutAsJsonAsync($"/reservations/{orderId}", new { lines }, ct);
        if (response.StatusCode == HttpStatusCode.Conflict) return false;
        response.EnsureSuccessStatusCode();
        return true;
    }

    public async Task ReleaseAsync(Guid orderId, CancellationToken ct) =>
        (await http.DeleteAsync($"/reservations/{orderId}", ct)).EnsureSuccessStatusCode().Dispose();
}
