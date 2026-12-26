namespace ShopFlow.FlashSale.Desks;

/// <summary>Version 1, pessimistic: SELECT ... FOR UPDATE. Everybody stands in one line in front of one row, connection in hand.</summary>
public sealed class RowLockDesk(SaleDatabase database, ITrouble trouble) : ISaleDesk
{
    public async Task<BuyOutcome> BuyAsync(long customerId, CancellationToken ct)
    {
        await using var connection = await database.OpenAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);   // leaving without a commit rolls back and frees the row

        var stock = await connection.ScalarAsync<int>("SELECT stock FROM sale_item WHERE item_id = $1 FOR UPDATE", ct, database.Item);
        if (stock <= 0) return BuyOutcome.SoldOut;
        await trouble.AtAsync(SaleStep.BeforeWrite);

        if (await connection.ExecuteAsync("INSERT INTO purchase (item_id, customer_id) VALUES ($1, $2) ON CONFLICT DO NOTHING", ct, database.Item, customerId) == 0)
            return BuyOutcome.AlreadyBought;
        await connection.ExecuteAsync("UPDATE sale_item SET stock = $2 WHERE item_id = $1", ct, database.Item, stock - 1);
        await trouble.AtAsync(SaleStep.BeforeCommit);
        await transaction.CommitAsync(ct);
        return BuyOutcome.Sold;
    }
}
