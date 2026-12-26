using Npgsql;

namespace ShopFlow.FlashSale.Desks;

/// <summary>Version 2a, optimistic: read without a lock, write only if nobody has written since. The loser starts again.</summary>
public sealed class OptimisticDesk(SaleDatabase database, SaleSettings settings, SaleCounters counters, ITrouble trouble) : ISaleDesk
{
    public async Task<BuyOutcome> BuyAsync(long customerId, CancellationToken ct)
    {
        for (var attempt = 1; attempt <= settings.MaxAttempts; attempt++)
        {
            if (await TryAsync(customerId, ct) is { } outcome) return outcome;
            counters.Conflict();
            await Task.Delay(Random.Shared.Next(1, 10 * attempt), ct);   // everybody lost at the same moment: do not come back at the same moment
        }
        return BuyOutcome.Busy;
    }

    /// <returns>Null: somebody else was faster.</returns>
    private async Task<BuyOutcome?> TryAsync(long customerId, CancellationToken ct)
    {
        await using var connection = await database.OpenAsync(ct);
        int stock;
        long version;
        await using (var command = connection.Command("SELECT stock, version FROM sale_item WHERE item_id = $1", database.Item))
        await using (var reader = await command.ExecuteReaderAsync(ct))
        {
            if (!await reader.ReadAsync(ct)) return BuyOutcome.Closed;
            (stock, version) = (reader.GetInt32(0), reader.GetInt64(1));
        }
        if (stock <= 0) return BuyOutcome.SoldOut;
        await trouble.AtAsync(SaleStep.BeforeWrite);

        await using var transaction = await connection.BeginTransactionAsync(ct);
        if (await connection.ExecuteAsync("UPDATE sale_item SET stock = $2, version = version + 1 WHERE item_id = $1 AND version = $3",
                ct, database.Item, stock - 1, version) == 0) return null;
        if (await connection.ExecuteAsync("INSERT INTO purchase (item_id, customer_id) VALUES ($1, $2) ON CONFLICT DO NOTHING", ct, database.Item, customerId) == 0)
            return BuyOutcome.AlreadyBought;
        await trouble.AtAsync(SaleStep.BeforeCommit);
        await transaction.CommitAsync(ct);
        return BuyOutcome.Sold;
    }
}

/// <summary>Version 2b: let the database do the arithmetic. One statement, one round trip, nothing to retry.</summary>
public sealed class ConditionalDesk(SaleDatabase database) : ISaleDesk
{
    public async Task<BuyOutcome> BuyAsync(long customerId, CancellationToken ct)
    {
        try
        {
            var sold = await database.ScalarAsync<long>("""
                WITH taken AS (UPDATE sale_item SET stock = stock - 1 WHERE item_id = $1 AND stock > 0 RETURNING item_id)
                INSERT INTO purchase (item_id, customer_id) SELECT item_id, $2 FROM taken RETURNING customer_id
                """, ct, database.Item, customerId);
            return sold == customerId ? BuyOutcome.Sold : BuyOutcome.SoldOut;
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            return BuyOutcome.AlreadyBought;   // the whole statement failed, so the stock is untouched, too
        }
    }
}
