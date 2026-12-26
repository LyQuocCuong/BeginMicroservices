using System.Collections.Concurrent;

namespace ShopFlow.Shop;

public sealed record ReserveRequest(string Sku, int Quantity);
public sealed record MoneyRequest(string OrderId, decimal Amount);
public sealed record MailRequest(string Key, string OrderId, string Template);
public sealed record Shipment(string Status, string? Tracking);

/// <summary>What really happened to one order, as the neighbours see it. Tests and drills read this, not what Fulfilment claims.</summary>
public sealed record Ledger(int Reserved, int Charges, decimal Charged, decimal Refunded, bool Shipped, int FraudChecks, IReadOnlyList<string> Mails);

/// <summary>
/// Everything is in memory. Each call can be repeated with the same key without a second effect (Lab 04), except a payment
/// WITHOUT an Idempotency-Key: that one charges the card every time, like many real providers.
/// </summary>
public static class ShopHost
{
    public static WebApplication Build(string[] args, string url)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = args, ContentRootPath = AppContext.BaseDirectory });
        builder.WebHost.UseUrls(url);
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        builder.Services.AddSingleton<Books>();
        var app = builder.Build();

        app.Use(async (context, next) =>
        {
            // Trouble on demand: "down" answers 503 and does nothing; "lose-reply" does the work and then hangs up.
            var trouble = context.RequestServices.GetRequiredService<Books>().NextTrouble(context.Request);
            if (trouble == "down") { context.Response.StatusCode = 503; return; }
            if (trouble != "lose-reply") { await next(context); return; }
            context.Response.Body = Stream.Null;
            await next(context);
            context.Abort();
        });

        app.MapPut("/reservations/{orderId}", (string orderId, ReserveRequest r, Books b) => b.Reserve(orderId, r) ? Results.Ok() : Results.Conflict());
        app.MapDelete("/reservations/{orderId}", (string orderId, Books b) => b.Release(orderId));
        app.MapPost("/payments", (MoneyRequest r, HttpRequest http, Books b) => b.Charge(r, http.Headers["Idempotency-Key"]) ? Results.Ok() : Results.StatusCode(402));
        app.MapPost("/refunds", (MoneyRequest r, Books b) => b.Refund(r.OrderId));
        app.MapPut("/shipments/{orderId}", (string orderId, Books b) => b.Book(orderId));
        app.MapGet("/shipments/{orderId}", (string orderId, Books b) => b.Shipment(orderId));
        app.MapDelete("/shipments/{orderId}", (string orderId, Books b) => b.CancelShipment(orderId));
        app.MapGet("/fraud/{orderId}", (string orderId, Books b) => b.CheckFraud(orderId));
        app.MapPost("/mails", (MailRequest r, Books b) => b.Mail(r));

        app.MapPut("/lab/stock/{sku}/{quantity:int}", (string sku, int quantity, Books b) => b.SetStock(sku, quantity));
        app.MapPut("/lab/carrier/{milliseconds:int}", (int milliseconds, Books b) => b.CarrierTakes = TimeSpan.FromMilliseconds(milliseconds));
        app.MapPut("/lab/trouble/{service}/{kind}/{times:int}", (string service, string kind, int times, Books b) => b.Trouble(service, kind, times));
        app.MapGet("/lab/ledger/{orderId}", (string orderId, Books b) => b.Ledger(orderId));
        app.MapGet("/lab/ledger", (Books b) => b.All());
        return app;
    }
}

public sealed class Books
{
    private sealed class Entry
    {
        public string Sku = "";
        public int Reserved, Charges, FraudChecks;
        public decimal Charged, Refunded;
        public DateTimeOffset? BookedAt;
        public List<string> Mails = [];
        public Ledger ToLedger() => new(Reserved, Charges, Charged, Refunded, BookedAt is not null, FraudChecks, [.. Mails]);
    }

    private readonly Lock _gate = new();
    private readonly Dictionary<string, Entry> _orders = [];
    private readonly Dictionary<string, int> _stock = [];
    private readonly HashSet<string> _seenKeys = [];
    private readonly ConcurrentDictionary<string, (string Kind, int Times)> _trouble = new();

    /// <summary>The carrier needs this long before it confirms a shipment.</summary>
    public TimeSpan CarrierTakes { get; set; } = TimeSpan.Zero;

    public bool Reserve(string orderId, ReserveRequest request)
    {
        lock (_gate)
        {
            var entry = Of(orderId);
            if (entry.Reserved > 0) return true;
            var left = _stock.GetValueOrDefault(request.Sku, 1_000_000);
            if (left < request.Quantity) return false;
            _stock[request.Sku] = left - request.Quantity;
            (entry.Sku, entry.Reserved) = (request.Sku, request.Quantity);
            return true;
        }
    }

    public void Release(string orderId)
    {
        lock (_gate)
        {
            var entry = Of(orderId);
            if (entry.Reserved == 0) return;
            _stock[entry.Sku] += entry.Reserved;
            entry.Reserved = 0;
        }
    }

    /// <summary>False: the card is declined. That is an answer, not a failure: asking again changes nothing.</summary>
    public bool Charge(MoneyRequest request, string? key)
    {
        lock (_gate)
        {
            if (request.OrderId.Contains("no-money")) return false;
            if (!string.IsNullOrEmpty(key) && !_seenKeys.Add(key)) return true;
            var entry = Of(request.OrderId);
            entry.Charges++;
            entry.Charged += request.Amount;
            return true;
        }
    }

    /// <summary>Gives back whatever was taken. Nothing was taken: nothing happens.</summary>
    public void Refund(string orderId)
    {
        lock (_gate) { var entry = Of(orderId); entry.Refunded = entry.Charged; }
    }

    public void Book(string orderId) { lock (_gate) Of(orderId).BookedAt ??= DateTimeOffset.UtcNow; }
    public void CancelShipment(string orderId) { lock (_gate) Of(orderId).BookedAt = null; }

    public Shipment Shipment(string orderId)
    {
        lock (_gate)
        {
            if (orderId.Contains("no-address")) return new("Refused", null);
            return Of(orderId).BookedAt is { } at && DateTimeOffset.UtcNow - at >= CarrierTakes ? new("Booked", $"SHIP-{orderId}") : new("Waiting", null);
        }
    }

    public bool CheckFraud(string orderId) { lock (_gate) Of(orderId).FraudChecks++; return !orderId.Contains("fraud"); }
    public void Mail(MailRequest mail) { lock (_gate) if (_seenKeys.Add(mail.Key)) Of(mail.OrderId).Mails.Add(mail.Template); }
    public void SetStock(string sku, int quantity) { lock (_gate) _stock[sku] = quantity; }
    public Ledger Ledger(string orderId) { lock (_gate) return Of(orderId).ToLedger(); }
    public Dictionary<string, Ledger> All() { lock (_gate) return _orders.ToDictionary(o => o.Key, o => o.Value.ToLedger()); }

    public void Trouble(string service, string kind, int times) => _trouble[service] = (kind, times);

    public string? NextTrouble(HttpRequest request)
    {
        var service = request.Path.Value!.Split('/')[1];
        while (_trouble.TryGetValue(service, out var now) && now.Times > 0)
            if (_trouble.TryUpdate(service, (now.Kind, now.Times - 1), now)) return now.Kind;
        return null;
    }

    private Entry Of(string orderId) => _orders.TryGetValue(orderId, out var entry) ? entry : _orders[orderId] = new();
}
