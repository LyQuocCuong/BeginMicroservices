namespace ShopFlow.Ordering;

public sealed record PlaceOrderRequest(string Sku, decimal Total);

public sealed class PlaceOrder(OrderStore orders, PaymentClient payments, OrderingOptions options)
{
    public Task<IResult> HandleAsync(Guid id, PlaceOrderRequest request, CancellationToken ct)
    {
        if (request.Total <= 0) return Task.FromResult(Results.Problem("Total must be positive", statusCode: 400));
        var order = new Order(id, request.Sku, request.Total, OrderStatus.PendingPayment);
        return options.HoldConnection ? PayInsideTransactionAsync(order, ct) : SaveFirstAsync(order, ct);
    }

    /// <summary>
    /// The design of the incident: "one transaction, so an unpaid order never exists". The database connection is
    /// occupied for as long as Payment takes to answer.
    /// </summary>
    private async Task<IResult> PayInsideTransactionAsync(Order order, CancellationToken ct)
    {
        await using var connection = await orders.Database.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        if (!await OrderStore.InsertAsync(connection, order with { Status = OrderStatus.Paid }, ct)) return Results.Ok(order.Id);

        switch (await payments.ChargeAsync(order, ct))
        {
            case PaymentAnswer.Paid:
                await transaction.CommitAsync(ct);
                return Results.Created($"/orders/{order.Id}", order with { Status = OrderStatus.Paid });
            case PaymentAnswer.Declined:
                return Results.Problem("The card was declined", statusCode: 402);
            default:
                return Results.Problem("Payment does not answer", statusCode: 503);
        }
    }

    /// <summary>
    /// Save, let go of the database, then pay. If Payment does not answer in time the order is still a fact: it stays
    /// "payment pending" and <see cref="PendingPayments"/> finishes it later with the same id.
    /// </summary>
    private async Task<IResult> SaveFirstAsync(Order order, CancellationToken ct)
    {
        var saved = await orders.SaveAsync(order, ct);
        if (saved.Status == OrderStatus.Paid) return Results.Ok(saved);
        if (saved.Status == OrderStatus.Declined) return Results.Problem("The card was declined", statusCode: 402);

        switch (await payments.ChargeAsync(saved, ct))
        {
            case PaymentAnswer.Paid:
                await orders.FinishAsync(saved.Id, OrderStatus.Paid, CancellationToken.None);
                return Results.Created($"/orders/{saved.Id}", saved with { Status = OrderStatus.Paid });
            case PaymentAnswer.Declined:   // a clear "no" is an answer: no fallback for it
                await orders.FinishAsync(saved.Id, OrderStatus.Declined, CancellationToken.None);
                return Results.Problem("The card was declined", statusCode: 402);
            default:
                return options.AcceptPending
                    ? Results.Accepted($"/orders/{saved.Id}", saved)
                    : Results.Problem("Payment does not answer", statusCode: 503);
        }
    }
}
