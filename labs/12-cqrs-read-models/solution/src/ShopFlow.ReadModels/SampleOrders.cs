namespace ShopFlow.ReadModels;

public sealed record Product(string Sku, string Name, decimal Price);
public sealed record Customer(string Id, PersonalData Person);

/// <summary>What the five services know together about one order.</summary>
public sealed record SampleOrder(string OrderId, string CustomerId, IReadOnlyList<OrderLine> Lines, DateTimeOffset PlacedAt,
    DateTimeOffset? PaidAt, string? PaymentMethod, DateTimeOffset? ShippedAt, string? Carrier, string? TrackingCode)
{
    public decimal Amount => Lines.Sum(l => l.Quantity * l.Price);

    /// <summary>The events that Ordering has published about this order.</summary>
    public IEnumerable<OrderEvent> ToEvents(Customer customer, byte[] key)
    {
        yield return Event(OrderEventType.OrderPlaced, PlacedAt) with { Lines = Lines, Person = PersonalDataVault.Seal(key, customer.Id, customer.Person) };
        if (PaidAt is { } paid) yield return Event(OrderEventType.OrderPaid, paid) with { PaymentMethod = PaymentMethod };
        if (ShippedAt is { } shipped) yield return Event(OrderEventType.OrderShipped, shipped) with { Carrier = Carrier, TrackingCode = TrackingCode };
    }

    private OrderEvent Event(OrderEventType type, DateTimeOffset at) => new(Guid.CreateVersion7(), OrderId, (int)type, type, "VN", Amount, at, CustomerId);
}

/// <summary>Made-up data. The same numbers give the same data, so the simulated services and the topic agree without talking to each other.</summary>
public static class SampleOrders
{
    private static readonly string[] Family = ["Nguyễn", "Trần", "Lê", "Phạm", "Hoàng", "Đặng", "Bùi", "Đỗ", "Hồ", "Ngô"];
    private static readonly string[] Middle = ["Thị", "Văn", "Minh", "Ngọc", "Đức", "Thu", "Quang"];
    private static readonly string[] Given = ["Ánh", "Bình", "Châu", "Dũng", "Đạt", "Giang", "Hạnh", "Khánh", "Lợi", "Phượng", "Quý", "Thảo", "Uyên", "Yến"];
    private static readonly string[] Methods = ["card", "card", "momo", "cod", "cod"];
    private static readonly string[] Carriers = ["GHN", "GHTK", "VNPOST"];

    /// <summary>The newest order. Fixed, so that every run gives the same data.</summary>
    public static readonly DateTimeOffset Today = new(2026, 12, 20, 0, 0, 0, TimeSpan.Zero);

    public static IReadOnlyList<Product> Products { get; } =
        [.. Enumerable.Range(1, 200).Select(n => new Product($"SKU-{n:D4}", $"Product {n}", 50_000m + n * 5_000m))];

    /// <summary>The phone numbers are fake on purpose: 09000 and the number of the customer.</summary>
    public static Customer Customer(int n) => new($"C-{n:D5}", new PersonalData(
        $"{Family[(n - 1) % 10]} {Middle[(n - 1) / 10 % 7]} {Given[(n - 1) / 70 % 14]}", $"09000{n:D5}", $"{n} Lê Lợi, Quận 1, TP.HCM"));

    /// <summary>90 days of orders. Orders of the last 3 days are not shipped yet, those of the last 12 hours not paid. C-00001 gets 1% of all.</summary>
    public static IEnumerable<SampleOrder> Create(int orders, int customers = 2_000)
    {
        var random = new Random(12);
        for (var n = 1; n <= orders; n++)
        {
            var customer = random.Next(100) == 0 ? 1 : random.Next(1, customers + 1);
            OrderLine[] lines = [.. Enumerable.Range(0, random.Next(1, 4)).Select(_ => Products[random.Next(Products.Count)]).DistinctBy(p => p.Sku)
                .Select(p => new OrderLine(p.Sku, p.Name, random.Next(1, 4), p.Price))];
            var placed = Today - TimeSpan.FromDays(90) * (1 - (double)n / orders);
            var paid = Today - placed > TimeSpan.FromHours(12);
            var shipped = Today - placed > TimeSpan.FromDays(3);
            var (method, carrier) = (Methods[random.Next(Methods.Length)], Carriers[random.Next(Carriers.Length)]);
            var (payDelay, shipDelay) = (TimeSpan.FromMinutes(random.Next(1, 600)), TimeSpan.FromHours(random.Next(12, 70)));
            yield return new SampleOrder($"SO-{n:D7}", $"C-{customer:D5}", lines, placed,
                paid ? placed + payDelay : null, paid ? method : null,
                shipped ? placed + shipDelay : null, shipped ? carrier : null, shipped ? $"{carrier}{n:D8}" : null);
        }
    }

    public static int NumberOf(string customerId) => int.Parse(customerId.AsSpan(2), System.Globalization.CultureInfo.InvariantCulture);
}
