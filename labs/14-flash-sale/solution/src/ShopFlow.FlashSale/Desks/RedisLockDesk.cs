namespace ShopFlow.FlashSale.Desks;

/// <summary>Version 3: the read-then-write of the last sale, behind a lock in Redis.</summary>
public sealed class RedisLockDesk(SaleLock saleLock, SaleDatabase database, SaleSettings settings, ITrouble trouble) : ISaleDesk
{
    public async Task<BuyOutcome> BuyAsync(long customerId, CancellationToken ct)
    {
        await using var lease = await saleLock.AcquireAsync(ct);
        if (lease is null) return BuyOutcome.Busy;
        return settings.Fencing ? await BuyFencedAsync(customerId, lease.Token, ct) : await BuyTrustingTheLockAsync(customerId, ct);
    }

    /// <summary>Correct only as long as nobody holds the lock longer than its lease. Nothing here notices when somebody does.</summary>
    private async Task<BuyOutcome> BuyTrustingTheLockAsync(long customerId, CancellationToken ct)
    {
        await using var connection = await database.OpenAsync(ct);
        var stock = await connection.ScalarAsync<int>("SELECT stock FROM sale_item WHERE item_id = $1", ct, database.Item);
        if (stock <= 0) return BuyOutcome.SoldOut;
        await trouble.AtAsync(SaleStep.BeforeWrite);

        await using var transaction = await connection.BeginTransactionAsync(ct);
        if (await connection.ExecuteAsync("INSERT INTO purchase (item_id, customer_id) VALUES ($1, $2) ON CONFLICT DO NOTHING", ct, database.Item, customerId) == 0)
            return BuyOutcome.AlreadyBought;
        await connection.ExecuteAsync("UPDATE sale_item SET stock = $2 WHERE item_id = $1", ct, database.Item, stock - 1);
        await trouble.AtAsync(SaleStep.BeforeCommit);
        await transaction.CommitAsync(ct);
        return BuyOutcome.Sold;
    }

    /// <summary>PostgreSQL remembers the highest token it has seen, already when we READ. A holder with an older one can no longer write.</summary>
    private async Task<BuyOutcome> BuyFencedAsync(long customerId, long token, CancellationToken ct)
    {
        await using var connection = await database.OpenAsync(ct);
        var stock = await connection.ScalarAsync<int?>("UPDATE sale_item SET fence = $2 WHERE item_id = $1 AND fence < $2 RETURNING stock", ct, database.Item, token);
        if (stock is null) return BuyOutcome.Busy;   // a newer holder was here before us
        if (stock <= 0) return BuyOutcome.SoldOut;
        await trouble.AtAsync(SaleStep.BeforeWrite);

        await using var transaction = await connection.BeginTransactionAsync(ct);
        if (await connection.ExecuteAsync("UPDATE sale_item SET stock = $2 WHERE item_id = $1 AND fence = $3", ct, database.Item, stock.Value - 1, token) == 0)
            return BuyOutcome.Busy;                  // a newer holder came while we were away
        if (await connection.ExecuteAsync("INSERT INTO purchase (item_id, customer_id) VALUES ($1, $2) ON CONFLICT DO NOTHING", ct, database.Item, customerId) == 0)
            return BuyOutcome.AlreadyBought;
        await trouble.AtAsync(SaleStep.BeforeCommit);
        await transaction.CommitAsync(ct);
        return BuyOutcome.Sold;
    }
}
