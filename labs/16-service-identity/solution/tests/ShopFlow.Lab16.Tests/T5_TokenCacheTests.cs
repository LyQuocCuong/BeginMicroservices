using System.Net;
using System.Net.Http.Json;
using ShopFlow.Identity;

namespace ShopFlow.Lab16.Tests;

/// <summary>TODO 7: Keycloak must not become the busiest service of all. And a cache of tokens must never mix up two users.</summary>
public sealed class T5_TokenCacheTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class CountingKeycloak(int expiresIn, HttpStatusCode first = HttpStatusCode.OK) : HttpMessageHandler
    {
        private int _calls;
        public int Calls => _calls;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var call = Interlocked.Increment(ref _calls);
            await Task.Yield();
            return call == 1 && first != HttpStatusCode.OK ? new(first)
                : new(HttpStatusCode.OK) { Content = JsonContent.Create(new { access_token = $"token-{call}", expires_in = expiresIn }) };
        }
    }

    private static TokenClient Client(CountingKeycloak keycloak) =>
        new(new HttpClient(keycloak), new AuthOptions(ForgedIssuer.Name, "ordering", "ordering", "secret"), new TokenCache());

    [Fact]
    public async Task A_hundred_requests_at_once_ask_for_one_token()
    {
        var keycloak = new CountingKeycloak(expiresIn: 300);
        var client = Client(keycloak);
        var tokens = await Task.WhenAll(Enumerable.Range(0, 100).Select(_ => Task.Run(() => client.AsMyselfAsync("payments.read", Ct))));
        tokens.Distinct().ShouldHaveSingleItem();
        keycloak.Calls.ShouldBe(1);
    }

    [Fact]
    public async Task Every_user_and_every_scope_has_a_token_of_its_own()
    {
        var keycloak = new CountingKeycloak(expiresIn: 300);
        var client = Client(keycloak);
        string[] tokens =
        [
            await client.OnBehalfOfAsync("user-a", "payment", "payments.refund", Ct), await client.OnBehalfOfAsync("user-b", "payment", "payments.refund", Ct),
            await client.OnBehalfOfAsync("user-a", "payment", "payments.read", Ct), await client.AsMyselfAsync("payments.refund", Ct),
        ];
        tokens.Distinct().Count().ShouldBe(4);
        (await client.OnBehalfOfAsync("user-a", "payment", "payments.refund", Ct)).ShouldBe(tokens[0]);
        keycloak.Calls.ShouldBe(4);
    }

    [Fact]
    public async Task A_token_that_is_about_to_expire_is_not_kept()
    {
        var keycloak = new CountingKeycloak(expiresIn: 20);
        var client = Client(keycloak);
        await client.AsMyselfAsync("payments.read", Ct);
        await client.AsMyselfAsync("payments.read", Ct);
        keycloak.Calls.ShouldBe(2);
    }

    [Fact]
    public async Task A_failure_is_not_remembered()
    {
        var client = Client(new CountingKeycloak(expiresIn: 300, first: HttpStatusCode.ServiceUnavailable));
        await Should.ThrowAsync<IdentityProviderAwayException>(() => client.AsMyselfAsync("payments.read", Ct));
        (await client.AsMyselfAsync("payments.read", Ct)).ShouldBe("token-2");
    }
}
