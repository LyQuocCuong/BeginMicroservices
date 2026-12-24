using ShopFlow.Shop;

namespace ShopFlow.Host;

public static class Endpoints
{
    public static void MapCheckout(this WebApplication app) =>
        app.MapPost("/checkout", async (CheckoutRequest request, Checkout checkout, CancellationToken ct) =>
        {
            try
            {
                var result = await checkout.PlaceAsync(request, ct);
                return result.Status switch
                {
                    CheckoutStatus.Placed => Results.Ok(result),
                    CheckoutStatus.UnknownProduct => Results.NotFound(),
                    CheckoutStatus.OutOfStock => Results.Problem("Out of stock", statusCode: 409),
                    _ => Results.Problem("Payment declined", statusCode: 402),
                };
            }
            catch (HttpRequestException ex)
            {
                // This branch does not exist in the monolith: a method call cannot be "unavailable".
                return Results.Problem($"A dependency is unavailable: {ex.Message}", statusCode: 503);
            }
        });

    public static void MapCatalog(this WebApplication app) =>
        app.MapGet("/prices/{sku}", async (string sku, ICatalog catalog, CancellationToken ct) =>
            await catalog.GetPriceAsync(sku, ct) is { } price ? Results.Ok(new PriceReply(price)) : Results.NotFound());

    public static void MapInventory(this WebApplication app)
    {
        app.MapGet("/stock/{sku}", async (string sku, IInventory inventory, CancellationToken ct) =>
            new StockReply(await inventory.GetAvailableAsync(sku, ct)));
        app.MapPost("/reservations", async (StockCommand command, IInventory inventory, CancellationToken ct) =>
            await inventory.ReserveAsync(command.Sku, command.Quantity, ct) ? Results.NoContent() : Results.Conflict());
        app.MapPost("/releases", async (StockCommand command, IInventory inventory, CancellationToken ct) =>
        {
            await inventory.ReleaseAsync(command.Sku, command.Quantity, ct);
            return Results.NoContent();
        });
    }

    public static void MapPayment(this WebApplication app) =>
        app.MapPost("/charges", async (ChargeCommand command, IPayments payments, CancellationToken ct) =>
            await payments.ChargeAsync(command.OrderId, command.Amount, ct) ? Results.NoContent() : Results.StatusCode(402));
}
