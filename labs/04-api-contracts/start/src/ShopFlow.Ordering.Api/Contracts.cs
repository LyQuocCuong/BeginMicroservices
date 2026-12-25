using System.ComponentModel;
using System.ComponentModel.DataAnnotations;

namespace ShopFlow.Ordering.Api;

// The contracts are records of their own, never the row of the database: a column can be renamed without any client noticing.

public enum OrderStatus { Placed, Paid, Shipped }

public sealed record PlaceOrder([property: Required, MaxLength(32)] string Sku, [property: Range(1, 99)] int Quantity);

// ---------------------------------------------------------------- v1: 30% of the phones still run an app built on it.

// TODO Lab 04 (1): last Friday "Total" was changed here from a plain number to Money, and the old app crashed. Give v1 back the
//                  shape that is published in contracts/orders-v1.json. Clients that want the currency get it from v2.
public sealed record OrderV1(Guid Id, string Sku, int Quantity, Money Total, OrderStatus Status, DateTimeOffset CreatedAt)
{
    public static OrderV1 From(Order o) => new(o.Id, o.Sku, o.Quantity, new Money(o.TotalAmount, o.Currency), o.Status, o.CreatedAt);
}

/// <summary>v1 answered errors in its own format before ProblemDetails. The old app reads this field, so it stays.</summary>
public sealed record ErrorV1(string Error);

// ---------------------------------------------------------------- v2

public sealed record Money(decimal Amount, string Currency);

public sealed record OrderV2(Guid Id, string Sku, int Quantity, Money Total, OrderStatus Status, DateTimeOffset CreatedAt)
{
    public static OrderV2 From(Order o) => new(o.Id, o.Sku, o.Quantity, new Money(o.TotalAmount, o.Currency), o.Status, o.CreatedAt);
}

/// <summary>An object, not a bare array like v1: new fields can be added next to the items later.</summary>
public sealed record OrderPage(
    IReadOnlyList<OrderV2> Items,
    [property: Description("Send it back as `cursor` to get the next page. Null on the last page. Opaque: do not parse it.")] string? NextCursor);
