namespace ShopFlow.Shop;

// The three modules the checkout needs. In the monolith they are objects in the same process; in the
// "microservices" version each one is an HTTP client. The checkout cannot tell the difference — operations can.

public interface ICatalog
{
    Task<decimal?> GetPriceAsync(string sku, CancellationToken ct);
}

public interface IInventory
{
    /// <summary>Returns false when there is not enough stock.</summary>
    Task<bool> ReserveAsync(string sku, int quantity, CancellationToken ct);
    Task ReleaseAsync(string sku, int quantity, CancellationToken ct);
    Task<int> GetAvailableAsync(string sku, CancellationToken ct);
}

public interface IPayments
{
    /// <summary>Returns false when the payment is declined. Throws when the payment module cannot be reached.</summary>
    Task<bool> ChargeAsync(Guid orderId, decimal amount, CancellationToken ct);
}

public sealed record CheckoutRequest(string Sku, int Quantity);

public enum CheckoutStatus { Placed, UnknownProduct, OutOfStock, PaymentDeclined }

public sealed record CheckoutResult(CheckoutStatus Status, Guid? OrderId = null, decimal Total = 0);

// Messages between the services (only used when the modules run in separate processes).
public sealed record PriceReply(decimal Price);
public sealed record StockCommand(string Sku, int Quantity);
public sealed record StockReply(int Available);
public sealed record ChargeCommand(Guid OrderId, decimal Amount);
