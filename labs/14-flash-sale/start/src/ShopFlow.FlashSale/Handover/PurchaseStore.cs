namespace ShopFlow.FlashSale;

public static class PurchaseStore
{
    /// <summary>
    /// Stores purchases that Redis has already granted. Safe to repeat: a customer who is already there changes neither the purchases nor the stock.
    /// </summary>
    /// <returns>How many were new.</returns>
    public static async Task<int> StorePurchasesAsync(this SaleDatabase database, long[] customers, CancellationToken ct) =>
        await database.ScalarAsync<int>("""
            WITH added AS (
                INSERT INTO purchase (item_id, customer_id) SELECT DISTINCT $1, c FROM unnest($2) c ON CONFLICT DO NOTHING RETURNING 1),
            counted AS (SELECT count(*)::int AS n FROM added)
            UPDATE sale_item SET stock = stock - counted.n FROM counted WHERE item_id = $1 RETURNING counted.n
            """, ct, database.Item, customers);
}
