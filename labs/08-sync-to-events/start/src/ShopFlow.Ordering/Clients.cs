using System.Net;
using System.Net.Http.Json;

namespace ShopFlow.Ordering;

public sealed record Price(string Sku, decimal Amount, long Version);

/// <summary>Every HTTP call Ordering can make. Compare who uses what: CheckoutChain needs all of it, Checkout needs one method.</summary>
public sealed class ServiceClients(IConfiguration configuration) : IDisposable
{
    public static readonly IReadOnlyDictionary<string, int> Ports = new Dictionary<string, int>
    { ["catalog"] = 5181, ["inventory"] = 5182, ["payment"] = 5183, ["notification"] = 5184, ["loyalty"] = 5185 };

    private readonly HttpClient _http = new(new SocketsHttpHandler { MaxConnectionsPerServer = 256 }) { Timeout = TimeSpan.FromSeconds(2) };

    private string Url(string service, string path) => $"{configuration[$"Services:{service}"] ?? $"http://localhost:{Ports[service]}"}{path}";

    /// <summary>Null: Catalog answered and does not know the product. Exception: Catalog did not answer.</summary>
    public async Task<Price?> PriceAsync(string sku, CancellationToken ct)
    {
        using var response = await _http.GetAsync(Url("catalog", $"/prices/{Uri.EscapeDataString(sku)}"), ct);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        return await response.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<Price>(ct);
    }

    public async Task<PriceSnapshot> AllPricesAsync(CancellationToken ct) =>
        (await _http.GetFromJsonAsync<PriceSnapshot>(Url("catalog", "/prices"), ct))!;

    /// <summary>False: Inventory answered "not enough stock". Exception: Inventory did not answer.</summary>
    public async Task<bool> ReserveAsync(Guid orderId, IReadOnlyList<CheckoutLine> lines, CancellationToken ct)
    {
        using var response = await _http.PostAsJsonAsync(Url("inventory", "/reservations"), new { orderId, lines }, ct);
        if (response.StatusCode == HttpStatusCode.Conflict) return false;
        response.EnsureSuccessStatusCode();
        return true;
    }

    public async Task ReleaseAsync(Guid orderId) =>
        (await _http.DeleteAsync(Url("inventory", $"/reservations/{orderId}"))).EnsureSuccessStatusCode();

    /// <summary>The old way: tell a service what to do and wait for it.</summary>
    public async Task WorkAsync(string service, OrderPlaced order, CancellationToken ct)
    {
        using var response = await _http.PostAsJsonAsync(Url(service, "/work"), order, ct);
        response.EnsureSuccessStatusCode();
    }

    public void Dispose() => _http.Dispose();
}
