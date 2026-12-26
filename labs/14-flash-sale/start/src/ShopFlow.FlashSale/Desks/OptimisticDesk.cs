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
    private Task<BuyOutcome?> TryAsync(long customerId, CancellationToken ct)
    {
        // TODO Lab 14 (2): read stock and version without any lock; no phone left means SoldOut; trouble step BeforeWrite.
        //   Then, in a transaction, write the new stock and raise the version, but only if the version is still the one that you have read.
        //   ExecuteAsync returns the number of changed rows: 0 means that somebody else was faster, return null and BuyAsync tries again.
        //   Store the purchase in the same transaction (a customer who is already there: AlreadyBought). Trouble step BeforeCommit, commit.
        throw new NotImplementedException("TODO Lab 14 (2)");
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
