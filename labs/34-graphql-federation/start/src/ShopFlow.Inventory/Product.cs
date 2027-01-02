namespace ShopFlow.Inventory;

// TODO Lab 34 (2): Inventory has nothing in the graph yet, so nobody can ask for Product.available.
//   - a Product of our own: an id and "available" (may it be null? what should a page look like when we are down?)
//   - a way in for the gateway, which customers do not see: [Lookup, Internal]
//   - one SELECT for many products
//   Then: .\lab.ps1 export, and look at schema.graphqls.
[QueryType]
public static partial class InventoryQueries
{
    // A schema needs at least one field. Delete it when you have your own.
    [Internal]
    public static string GetInventoryVersion() => "1";
}
