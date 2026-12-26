namespace ShopFlow.FlashSale.Desks;

/// <summary>The code of the last sale: read, decide, write. Between "read" and "write" anybody can sell the same phone.</summary>
public sealed class NaiveDesk(SaleDatabase database, ITrouble trouble) : ISaleDesk
{
    public async Task<BuyOutcome> BuyAsync(long customerId, CancellationToken ct)
    {
        await using var connection = await database.OpenAsync(ct);
        var stock = await connection.ScalarAsync<int>("SELECT stock FROM sale_item WHERE item_id = $1", ct, database.Item);
        if (stock <= 0) return BuyOutcome.SoldOut;
        await trouble.AtAsync(SaleStep.BeforeWrite);

        await using var transaction = await connection.BeginTransactionAsync(ct);
        if (await connection.ExecuteAsync("INSERT INTO purchase (item_id, customer_id) VALUES ($1, $2) ON CONFLICT DO NOTHING", ct, database.Item, customerId) == 0)
            return BuyOutcome.AlreadyBought;
        await connection.ExecuteAsync("UPDATE sale_item SET stock = $2 WHERE item_id = $1", ct, database.Item, stock - 1);
        await transaction.CommitAsync(ct);
        return BuyOutcome.Sold;
    }
}
