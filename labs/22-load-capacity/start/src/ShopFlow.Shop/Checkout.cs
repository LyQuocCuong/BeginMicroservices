using System.Diagnostics;
using Npgsql;

namespace ShopFlow.Shop;

public sealed record CheckoutRequest(int ProductId);
public sealed record CheckoutResult(Guid OrderId, bool Paid, long? InvoiceNo);

/// <summary>Order, invoice number and payment in one transaction: all of it, or nothing. Easy to understand, and correct.</summary>
/// <remarks>
/// TODO Lab 22 (4): measure first, then change this. Three steps instead of one:
///   1. Save the order as 'pending', without a number. Then give the connection back.
///   2. Ask the bank. No transaction and no connection while it thinks. If it says no, the order becomes 'declined'.
///   3. In a short transaction: take the next number, and set the order to 'paid' with it, only if it is still 'pending'.
///      No cancellation in this step: the customer has paid. The meter counts from the moment we have the row until the commit.
/// The invoice numbers still must not have gaps.
/// </remarks>
public sealed class Checkout(NpgsqlDataSource db, IPayments payments, InvoiceCounterMeter meter)
{
    public async Task<CheckoutResult> RunAsync(CheckoutRequest request, CancellationToken ct)
    {
        var id = Guid.CreateVersion7();
        await using var connection = await db.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);

        await using var next = new NpgsqlCommand("UPDATE invoice_counter SET last = last + 1 RETURNING last", connection, transaction);
        var number = (long)(await next.ExecuteScalarAsync(ct))!;
        var since = Stopwatch.GetTimestamp();                       // from here on, everybody else waits

        await using var insert = new NpgsqlCommand("INSERT INTO orders (id, product_id, amount, status, invoice_no) SELECT $1, id, price, 'paid', $3 FROM products WHERE id = $2 RETURNING amount", connection, transaction);
        insert.Parameters.Add(new() { Value = id });
        insert.Parameters.Add(new() { Value = request.ProductId });
        insert.Parameters.Add(new() { Value = number });
        var amount = (decimal)(await insert.ExecuteScalarAsync(ct) ?? throw new BadHttpRequestException("No such product"));

        var paid = await payments.ChargeAsync(id, amount, ct);
        if (paid) await transaction.CommitAsync(ct);
        else await transaction.RollbackAsync(ct);
        meter.Held(since);
        return new(id, paid, paid ? number : null);
    }
}
