namespace ShopFlow.Shop;

public sealed record ComposedLine(string Sku, string Name, int Quantity, decimal Price);
public sealed record ComposedOrder(string OrderId, string Status, string CustomerName, decimal Amount, DateTimeOffset PlacedAt,
    string? PaymentMethod, string? Carrier, string? TrackingCode, DateTimeOffset? ShippedAt, IReadOnlyList<ComposedLine> Lines);
/// <param name="Calls">HTTP calls that were needed.</param>
/// <param name="Rows">Rows that travelled over the network.</param>
public sealed record Composed(int Total, IReadOnlyList<ComposedOrder> Orders, int Calls, int Rows);

/// <summary>One request to the five services. Counts calls and rows, so that the price of a page is visible.</summary>
public sealed class ShopClient(HttpClient http)
{
    public const int MaxIds = 100;
    private int _calls, _rows;
    public int Calls => _calls;
    public int Rows => _rows;

    public Task<List<OrderDto>> OrdersOfAsync(string customerId, int take, CancellationToken ct) => ListAsync<OrderDto>($"/ordering/orders?customerId={customerId}&take={take}", ct);
    public Task<List<OrderDto>> OrdersAsync(IEnumerable<string> ids, CancellationToken ct) => ListAsync<OrderDto>($"/ordering/orders?ids={Join(ids)}", ct);
    public Task<CustomerDto> CustomerAsync(string id, CancellationToken ct) => GetAsync<CustomerDto>($"/customers/{id}", ct);
    public Task<List<CustomerDto>> CustomersAsync(IEnumerable<string> ids, CancellationToken ct) => ListAsync<CustomerDto>($"/customers?ids={Join(ids)}", ct);
    public Task<List<PaymentDto>> PaymentsAsync(IEnumerable<string> orderIds, CancellationToken ct) => ListAsync<PaymentDto>($"/payment/payments?orderIds={Join(orderIds)}", ct);
    public Task<List<ShipmentDto>> ShipmentsAsync(IEnumerable<string> orderIds, CancellationToken ct) => ListAsync<ShipmentDto>($"/fulfilment/shipments?orderIds={Join(orderIds)}", ct);
    public Task<List<ProductDto>> ProductsAsync(IEnumerable<string> skus, CancellationToken ct) => ListAsync<ProductDto>($"/catalog/products?skus={Join(skus)}", ct);

    public async Task<Slice<ShipmentDto>> ShipmentsByAsync(string carrier, int skip, int take, CancellationToken ct)
    {
        var slice = await GetAsync<Slice<ShipmentDto>>($"/fulfilment/shipments?carrier={carrier}&skip={skip}&take={take}", ct);
        Interlocked.Add(ref _rows, slice.Items.Count - 1);
        return slice;
    }

    private static string Join(IEnumerable<string> ids) => string.Join(',', ids);

    private async Task<List<T>> ListAsync<T>(string path, CancellationToken ct)
    {
        var list = await GetAsync<List<T>>(path, ct);
        Interlocked.Add(ref _rows, list.Count - 1);
        return list;
    }

    private async Task<T> GetAsync<T>(string path, CancellationToken ct)
    {
        Interlocked.Increment(ref _calls);
        Interlocked.Increment(ref _rows);
        return (await http.GetFromJsonAsync<T>(path, ct))!;
    }
}

/// <summary>API composition: ask every owner, join in memory.</summary>
public static class HistoryComposer
{
    /// <summary>The page of the ticket: one call after the other, and again for every order (N+1).</summary>
    public static async Task<Composed> NaiveAsync(ShopClient shop, string customerId, int take, CancellationToken ct)
    {
        var customer = await shop.CustomerAsync(customerId, ct);
        var orders = await shop.OrdersOfAsync(customerId, take, ct);
        List<ComposedOrder> page = [];
        foreach (var order in orders)
        {
            var payment = (await shop.PaymentsAsync([order.OrderId], ct)).FirstOrDefault();
            var shipment = (await shop.ShipmentsAsync([order.OrderId], ct)).FirstOrDefault();
            Dictionary<string, string> names = [];
            foreach (var line in order.Lines) names[line.Sku] = (await shop.ProductsAsync([line.Sku], ct))[0].Name;
            page.Add(Join(order, customer.Name, payment, shipment, names));
        }
        return new Composed(page.Count, page, shop.Calls, shop.Rows);
    }

    /// <summary>The same page with two rounds: first what we need to know the ids, then everything else at once, in one call per service.</summary>
    public static async Task<Composed> BatchedAsync(ShopClient shop, string customerId, int take, CancellationToken ct)
    {
        var customer = shop.CustomerAsync(customerId, ct);
        var orders = await shop.OrdersOfAsync(customerId, take, ct);
        string[] ids = [.. orders.Select(o => o.OrderId)];
        var payments = shop.PaymentsAsync(ids, ct);
        var shipments = shop.ShipmentsAsync(ids, ct);
        var products = shop.ProductsAsync(orders.SelectMany(o => o.Lines).Select(l => l.Sku).Distinct(), ct);
        await Task.WhenAll(customer, payments, shipments, products);

        var paid = payments.Result.ToDictionary(p => p.OrderId);
        var sent = shipments.Result.ToDictionary(s => s.OrderId);
        var names = products.Result.ToDictionary(p => p.Sku, p => p.Name);
        return new Composed(orders.Count,
            [.. orders.Select(o => Join(o, customer.Result.Name, paid.GetValueOrDefault(o.OrderId), sent.GetValueOrDefault(o.OrderId), names))], shop.Calls, shop.Rows);
    }

    /// <summary>
    /// The support grid: "paid by card, sent with GHN, newest shipment first, and how many are there?" Payment knows one filter, Fulfilment the
    /// other one and the sort. The total needs ALL shipments of the carrier, whatever the size of the page.
    /// </summary>
    public static async Task<Composed> GridAsync(ShopClient shop, string paymentMethod, string carrier, int take, CancellationToken ct)
    {
        var first = await shop.ShipmentsByAsync(carrier, 0, ShopClient.MaxIds, ct);
        var pages = Enumerable.Range(0, (first.Total + ShopClient.MaxIds - 1) / ShopClient.MaxIds).ToArray();
        var matches = new List<ShipmentDto>[pages.Length];
        await Parallel.ForEachAsync(pages, new ParallelOptions { MaxDegreeOfParallelism = 8, CancellationToken = ct }, async (n, token) =>
        {
            var shipments = n == 0 ? first.Items : (await shop.ShipmentsByAsync(carrier, n * ShopClient.MaxIds, ShopClient.MaxIds, token)).Items;
            var paid = (await shop.PaymentsAsync(shipments.Select(s => s.OrderId), token)).Where(p => p.Method == paymentMethod).Select(p => p.OrderId).ToHashSet();
            matches[n] = [.. shipments.Where(s => paid.Contains(s.OrderId))];
        });

        var total = matches.Sum(m => m.Count);
        var page = matches.SelectMany(m => m).Take(take).ToList();
        var orders = await shop.OrdersAsync(page.Select(s => s.OrderId), ct);
        var customers = shop.CustomersAsync(orders.Select(o => o.CustomerId).Distinct(), ct);
        var products = shop.ProductsAsync(orders.SelectMany(o => o.Lines).Select(l => l.Sku).Distinct(), ct);
        await Task.WhenAll(customers, products);

        var byId = orders.ToDictionary(o => o.OrderId);
        var people = customers.Result.ToDictionary(c => c.Id, c => c.Name);
        var names = products.Result.ToDictionary(p => p.Sku, p => p.Name);
        return new Composed(total, [.. page.Select(s => (Order: byId[s.OrderId], Shipment: s))
            .Select(x => Join(x.Order, people[x.Order.CustomerId], new PaymentDto(x.Order.OrderId, paymentMethod, default), x.Shipment, names))], shop.Calls, shop.Rows);
    }

    private static ComposedOrder Join(OrderDto o, string customer, PaymentDto? payment, ShipmentDto? shipment, IReadOnlyDictionary<string, string> names) =>
        new(o.OrderId, shipment is not null ? "Shipped" : payment is not null ? "Paid" : "Placed", customer, o.Amount, o.PlacedAt,
            payment?.Method, shipment?.Carrier, shipment?.TrackingCode, shipment?.ShippedAt,
            [.. o.Lines.Select(l => new ComposedLine(l.Sku, names[l.Sku], l.Quantity, l.Price))]);
}
