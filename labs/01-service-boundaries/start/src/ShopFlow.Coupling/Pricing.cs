using System.Net.Http.Json;

namespace ShopFlow.Coupling;

public sealed record CartLine(string Sku, int Quantity);
public sealed record Cart(CartLine[] Lines, string CustomerId, string Coupon, string City);
public sealed record Amount(decimal Value);

/// <summary>The rules, wherever they run.</summary>
public static class PricingRules
{
    public static decimal Price(string sku) => sku switch { "PHONE" => 20_000_000m, "CASE" => 250_000m, _ => 90_000m };
    public static decimal PromotionRate(DayOfWeek day) => day == DayOfWeek.Friday ? 0.05m : 0m;
    public static decimal TierRate(string customerId) => customerId.StartsWith("VIP") ? 0.10m : 0m;
    public static decimal CouponValue(string coupon) => coupon == "WELCOME" ? 100_000m : 0m;
    public static decimal ShippingFee(string city) => city == "HCM" ? 20_000m : 35_000m;

    public static decimal Total(decimal goods, decimal promotion, decimal tier, decimal coupon, decimal shipping) =>
        Math.Max(0, goods * (1 - promotion) * (1 - tier) - coupon) + shipping;

    public static decimal Quote(Cart cart, DayOfWeek day) => Total(
        cart.Lines.Sum(l => Price(l.Sku) * l.Quantity),
        PromotionRate(day), TierRate(cart.CustomerId), CouponValue(cart.Coupon), ShippingFee(cart.City));
}

public interface ICartPricing
{
    Task<decimal> QuoteAsync(Cart cart, CancellationToken ct = default);
}

/// <summary>After the merge: Pricing is a module inside Ordering again.</summary>
public sealed class LocalPricing(DayOfWeek day) : ICartPricing
{
    public Task<decimal> QuoteAsync(Cart cart, CancellationToken ct) => Task.FromResult(PricingRules.Quote(cart, day));
}

/// <summary>
/// The premature split: every method call of the old module became an HTTP call. Three lines, then promotion, tier,
/// coupon and shipping = 7 round trips for one total.
/// </summary>
public sealed class ChattyPricing(HttpClient http) : ICartPricing
{
    public async Task<decimal> QuoteAsync(Cart cart, CancellationToken ct)
    {
        decimal goods = 0;
        foreach (var line in cart.Lines) goods += await GetAsync($"/prices/{line.Sku}", ct) * line.Quantity;
        var promotion = await GetAsync("/promotion", ct);
        var tier = await GetAsync($"/tiers/{cart.CustomerId}", ct);
        var coupon = await GetAsync($"/coupons/{cart.Coupon}", ct);
        var shipping = await GetAsync($"/shipping/{cart.City}", ct);
        return PricingRules.Total(goods, promotion, tier, coupon, shipping);
    }

    private async Task<decimal> GetAsync(string path, CancellationToken ct) =>
        (await http.GetFromJsonAsync<Amount>(path, ct))!.Value;
}

/// <summary>Still a separate service, but the caller asks ONE question: "what does this cart cost?"</summary>
public sealed class CoarsePricing(HttpClient http) : ICartPricing
{
    public async Task<decimal> QuoteAsync(Cart cart, CancellationToken ct)
    {
        // TODO Lab 01 (3): ask ONE question instead of seven: POST the whole cart to /quotes and read an Amount.
        await Task.CompletedTask;
        throw new NotImplementedException("TODO Lab 01 (3)");
    }
}
