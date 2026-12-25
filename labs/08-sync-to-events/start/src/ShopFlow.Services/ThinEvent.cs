namespace ShopFlow.Services;

/// <summary>Break &amp; Fix: the event only says WHICH order. To do anything, every subscriber calls Ordering back.</summary>
public sealed class OrderPlacedThinHandler(OrderingClient ordering, OrderWork work)
{
    public async Task Handle(OrderPlacedThin placed, CancellationToken ct) => await work.DoAsync(await ordering.OrderAsync(placed.OrderId, ct), ct);
}

public sealed class OrderingClient(IConfiguration configuration) : IDisposable
{
    private sealed record Details(Guid Id, string CustomerId, DateTimeOffset PlacedAt, decimal Total, IReadOnlyList<PlacedLine> Lines);

    private readonly HttpClient _http = new()
    {
        BaseAddress = new Uri(configuration["Services:ordering"] ?? "http://localhost:5180"),
        Timeout = TimeSpan.FromSeconds(5),
    };

    public async Task<OrderPlaced> OrderAsync(Guid id, CancellationToken ct)
    {
        var order = (await _http.GetFromJsonAsync<Details>($"/orders/{id}", ct))!;
        return new OrderPlaced(order.Id, order.CustomerId, order.PlacedAt, order.Total, order.Lines);
    }

    public void Dispose() => _http.Dispose();
}
