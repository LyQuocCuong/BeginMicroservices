using ShopFlow.Messaging;
using ShopFlow.ServiceDefaults.Telemetry;

namespace ShopFlow.Ordering;

public sealed record PlaceOrderLine(string Sku, int Quantity);
/// <summary>Who the customer is does not stand in here: it comes from the token.</summary>
/// <param name="ExpectedTotal">What the page showed. Pages come from a cache: when the real total differs, we ask instead of charging it silently.</param>
/// <param name="InstallmentMonths">Missing or 0: paid at once. More: a person decides within three days (Lab 15).</param>
public sealed record PlaceOrderRequest(IReadOnlyList<PlaceOrderLine> Lines, decimal? ExpectedTotal = null, int? InstallmentMonths = null);

/// <summary>
/// The customer waits for two questions only: what does it cost, and is there stock? Everything else is a consequence of the
/// order, so it is told as an event. No database connection is held while another service is asked (Lab 07).
/// </summary>
public sealed class PlaceOrder(PriceClient prices, InventoryClient inventory, OrderStore orders, Checkouts checkouts, Outbox outbox, TimeProvider clock)
{
    public const int MaxLines = 50;
    public const int MaxInstallmentMonths = 36;

    public async Task<IResult> HandleAsync(string customerId, string? keyHeader, PlaceOrderRequest request, HttpResponse response, CancellationToken ct)
    {
        if (Problem(request) is { } problem) return Results.Problem(problem, statusCode: 400);
        if (IdempotencyKey.From(customerId, keyHeader, request) is not { } key)
            return Results.Problem($"Send {IdempotencyKey.Header}: a new UUID for every order, the same one when you repeat a request.", statusCode: 400);

        ServiceTelemetry.ThisIsAbout(key.ToOrderId());   // also when it fails: the customer has this trace, but no order yet
        if (await orders.FindByKeyAsync(key, ct) is { } earlier) return Replay(earlier, key, response);

        var (quoted, unknown) = await prices.QuoteAsync(request.Lines, ct);
        if (unknown.Count > 0) return Results.Problem($"Unknown product: {string.Join(", ", unknown)}", statusCode: 422);

        var order = new Order(key.ToOrderId(), Version: 1, customerId, Order.Pending, quoted.Sum(l => l.UnitPrice * l.Quantity), quoted,
            clock.GetUtcNow(), request.InstallmentMonths ?? 0);
        if (request.ExpectedTotal is { } expected && expected != order.Total)
            return Results.Problem("The price has changed. Show the new total and ask again.", statusCode: 409,
                extensions: new Dictionary<string, object?> { ["total"] = order.Total });

        // A timeout here means "unknown", not "no". The customer repeats the request with the same key, which leads to the same
        // order id and the same reservation. If he never does, AbandonedCheckouts finds the row that we write first, and gives the stock back.
        if (!await checkouts.BeginAsync(order.Id, ct)) return Expired();
        if (!await inventory.ReserveAsync(order.Id, request.Lines, ct))
        {
            await checkouts.ForgetAsync(order.Id, ct);
            return Results.Problem("Out of stock", statusCode: 409);
        }

        var inserted = false;
        try
        {
            await outbox.CommitAsync(async (tx, bus) =>
            {
                inserted = await OrderStore.InsertAsync(tx, order, key, ct);
                if (!inserted) return;
                await Checkouts.EndAsync(tx, order.Id, ct);
                await bus.PublishAsync(OrderPlaced.From(order));
                await bus.PublishAsync(OrderChanged.From(order, order.PlacedAt));
            }, ct);
        }
        catch (CheckoutExpiredException) { return Expired(); }
        if (inserted) return Results.Created($"/orders/{order.Id}", order);

        // The same key was used by a request that ran at the same time. Another body means another order id: give its stock back.
        var winner = (await orders.FindByKeyAsync(key, ct))!.Value;
        if (winner.Order.Id != order.Id) await inventory.ReleaseAsync(order.Id, ct);
        await checkouts.ForgetAsync(order.Id, ct);
        return Replay(winner, key, response);
    }

    private static IResult Expired() => Results.Problem(
        $"This attempt is too old, its goods have been given back. Order again with a new {IdempotencyKey.Header}.", statusCode: 409);

    private static IResult Replay((Order Order, byte[] Fingerprint) earlier, IdempotencyKey key, HttpResponse response)
    {
        if (!earlier.Fingerprint.AsSpan().SequenceEqual(key.Fingerprint))
            return Results.Problem($"This {IdempotencyKey.Header} was used for a different order", statusCode: 422);
        response.Headers["Idempotent-Replayed"] = "true";
        return Results.Created($"/orders/{earlier.Order.Id}", earlier.Order);
    }

    private static string? Problem(PlaceOrderRequest request) => request switch
    {
        { Lines: null or { Count: 0 or > MaxLines } } => $"An order has 1 to {MaxLines} lines",
        _ when request.Lines.Any(l => string.IsNullOrEmpty(l.Sku) || l.Quantity is < 1 or > 1000) => "Every line needs a sku and a quantity from 1 to 1000",
        _ when request.Lines.DistinctBy(l => l.Sku).Count() != request.Lines.Count => "A product may appear in one line only",
        { InstallmentMonths: < 0 or > MaxInstallmentMonths } => $"installmentMonths is a number from 0 to {MaxInstallmentMonths}",
        _ => null,
    };
}
