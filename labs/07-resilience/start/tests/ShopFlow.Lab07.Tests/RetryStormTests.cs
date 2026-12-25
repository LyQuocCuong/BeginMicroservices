using System.Net;

namespace ShopFlow.Lab07.Tests;

public sealed class RetryStormTests(PostgresFixture postgres) : ShopTest(postgres)
{
    private static (string, string)[] Tries(string client, int attempts) =>
        [($"{client}:Attempts", $"{attempts}"), ($"{client}:AttemptTimeoutMs", "20000"), ($"{client}:RetryDelayMs", "1")];

    private async Task<int> CallsForOneClickAsync(int web, int ordering, int payment)
    {
        Bank.Broken = true;
        var paymentUrl = await StartPaymentAsync(("Payment:ProviderAttempts", $"{payment}"));
        var orderingUrl = (await StartOrderingAsync(paymentUrl, settings: [("Ordering:AcceptPending", "false"), ("Ordering:BudgetMs", "0"), .. Tries("PaymentCall", ordering)])).Urls.Single();
        var webUrl = await StartWebAsync(orderingUrl, [("Web:BudgetMs", "0"), .. Tries("CheckoutCall", web)]);

        (await CheckoutAsync(webUrl)).StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        return Bank.Calls;
    }

    [Fact]
    public async Task Break_three_tiers_with_three_tries_turn_one_click_into_27_calls() =>
        (await CallsForOneClickAsync(web: 3, ordering: 3, payment: 3)).ShouldBe(27);

    [Fact]
    public async Task One_tier_with_three_tries_makes_three_calls() =>
        (await CallsForOneClickAsync(web: 1, ordering: 3, payment: 1)).ShouldBe(3);
}
