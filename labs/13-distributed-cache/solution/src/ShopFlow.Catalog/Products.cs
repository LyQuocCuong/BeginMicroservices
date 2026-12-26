using System.ComponentModel;

namespace ShopFlow.Catalog;

// sealed + ImmutableObject: HybridCache may hand the same instance to every request instead of deserializing a copy each time.

/// <summary>The public product page. It is the same for everybody, and that is exactly why it may be cached.</summary>
[ImmutableObject(true)]
public sealed record ProductPage(int Id, string Name, int Category, decimal Price, int Sold, IReadOnlyList<int> BoughtTogether);

[ImmutableObject(true)]
public sealed record CategoryPage(int Category, int Page, IReadOnlyList<CategoryItem> Items);

public sealed record CategoryItem(int Id, string Name, decimal Price);

/// <summary>What ONE customer sees: the page plus the price this customer negotiated.</summary>
public sealed record CustomerView(ProductPage Product, decimal YourPrice);

public sealed record CheckoutRequest(Guid OrderId, int ProductId, int Quantity, int CustomerId, decimal PriceShown);

/// <param name="UnitPrice">The price in the database at the moment of the order.</param>
public sealed record CheckoutResult(CheckoutOutcome Outcome, decimal UnitPrice);

public enum CheckoutOutcome { Placed, PriceChanged, UnknownProduct }
