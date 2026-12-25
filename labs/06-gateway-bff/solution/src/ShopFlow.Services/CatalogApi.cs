namespace ShopFlow.Services;

public sealed record Product(string Sku, string Name, string ImageUrl);

public static class CatalogApi
{
    // One call for all products of a page (Lab 05 showed why it is not one call per product).
    public static void Map(WebApplication app) =>
        app.MapGet("/products", (string skus) => skus.Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(sku => new Product(sku, $"Product {sku[4..]}", $"/images/{sku}.webp")));
}

public sealed record Shipment(int OrderId, string Carrier, string TrackingCode, string Status);

public static class ShippingApi
{
    // 404 here is an ANSWER: every fourth order has not been handed to a carrier yet.
    public static void Map(WebApplication app) =>
        app.MapGet("/shipments/{orderId:int}", (int orderId) => orderId % 4 == 0
            ? Results.NotFound()
            : Results.Ok(new Shipment(orderId, "FastShip", $"FS{orderId:000000}", "InTransit")));
}
