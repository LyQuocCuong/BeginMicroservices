using System.Diagnostics;
using Npgsql;

namespace ShopFlow.Shop;

public sealed record CheckoutRequest(int ProductId);
public sealed record CheckoutResult(Guid OrderId, bool Paid, long? InvoiceNo);

/// <summary>
/// Three steps, and the slow one (the bank) stands outside every transaction. The row with the invoice number is taken last
/// and given back at once, because all checkouts of all replicas stand in line for it.
/// </summary>
public sealed class Checkout(NpgsqlDataSource db, IPayments payments, InvoiceCounterMeter meter)
{
    public async Task<CheckoutResult> RunAsync(CheckoutRequest request, CancellationToken ct)
    {
        var id = Guid.CreateVersion7();
        decimal amount;
        await using (var insert = db.CreateCommand("INSERT INTO orders (id, product_id, amount, status) SELECT $1, id, price, 'pending' FROM products WHERE id = $2 RETURNING amount"))
        {
            insert.Parameters.Add(new() { Value = id });
            insert.Parameters.Add(new() { Value = request.ProductId });
            amount = (decimal)(await insert.ExecuteScalarAsync(ct) ?? throw new BadHttpRequestException("No such product"));
        }

        // No transaction and no connection here. If we crash after the bank has said yes, the order stays 'pending':
        // a job can ask the bank about it later, by its id. In a transaction it would be gone, and the money too.
        if (!await payments.ChargeAsync(id, amount, ct))
        {
            await using var decline = db.CreateCommand("UPDATE orders SET status = 'declined' WHERE id = $1");
            decline.Parameters.Add(new() { Value = id });
            await decline.ExecuteNonQueryAsync(CancellationToken.None);
            return new(id, false, null);
        }

        return new(id, true, await FinishAsync(id));
    }

    /// <summary>Marks the order as paid and gives it the next number: both, or none of them. No cancellation: the customer has paid.</summary>
    private async Task<long> FinishAsync(Guid id)
    {
        await using var connection = await db.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await using var next = new NpgsqlCommand("UPDATE invoice_counter SET last = last + 1 RETURNING last", connection, transaction);
        var number = (long)(await next.ExecuteScalarAsync())!;
        var since = Stopwatch.GetTimestamp();                       // from here on, everybody else waits

        await using var paid = new NpgsqlCommand("UPDATE orders SET status = 'paid', invoice_no = $2 WHERE id = $1 AND status = 'pending'", connection, transaction);
        paid.Parameters.Add(new() { Value = id });
        paid.Parameters.Add(new() { Value = number });
        if (await paid.ExecuteNonQueryAsync() != 1) throw new InvalidOperationException($"Order {id} is not pending any more");      // rolls back, so the number is not lost

        await transaction.CommitAsync();
        meter.Held(since);
        return number;
    }
}
