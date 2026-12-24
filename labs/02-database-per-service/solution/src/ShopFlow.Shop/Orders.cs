using Npgsql;

namespace ShopFlow.Shop;

public sealed record PlaceOrder(Guid OrderId, string Sku, int Quantity);

/// <summary>
/// Ordering. It used to insert the order and update the stock in ONE transaction; two databases cannot share one.
/// Now: reserve first (idempotent by order id), then insert the order, and give the stock back if that fails.
/// </summary>
public sealed class Orders(NpgsqlDataSource shopflow, Inventory inventory)
{
    public async Task<ReserveOutcome> PlaceAsync(PlaceOrder order, CancellationToken ct)
    {
        var outcome = await inventory.ReserveAsync(order.OrderId, order.Sku, order.Quantity, ct);
        if (outcome is not (ReserveOutcome.Reserved or ReserveOutcome.AlreadyReserved)) return outcome;

        try
        {
            await using var insert = shopflow.CreateCommand(
                "INSERT INTO ordering.orders (order_id, sku, quantity) VALUES ($1, $2, $3) ON CONFLICT DO NOTHING");
            insert.Parameters.Add(new() { Value = order.OrderId });
            insert.Parameters.Add(new() { Value = order.Sku });
            insert.Parameters.Add(new() { Value = order.Quantity });
            await insert.ExecuteNonQueryAsync(ct);
            return outcome;
        }
        catch when (outcome is ReserveOutcome.Reserved)
        {
            await inventory.ReleaseAsync(order.OrderId, order.Sku, CancellationToken.None);
            throw;
        }
    }
}
