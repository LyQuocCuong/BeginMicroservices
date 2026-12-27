using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Microsoft.IdentityModel.JsonWebTokens;

namespace ShopFlow.Component.Tests;

/// <summary>
/// The realm file decides who may do what between the services, so it is tested like code: a real Keycloak reads it, and the tests
/// ask for everything, also for what nobody should get.
/// </summary>
public sealed class RealmTests(RealmTests.Keycloak keycloak) : IClassFixture<RealmTests.Keycloak>
{
    private static readonly string[] Everything = ["pages.read", "orders.write", "orders.read", "orders.cancel", "history.read", "stock.read", "stock.reserve",
        "payments.charge", "instalments.decide", "prices.write", "support.read"];

    [Theory]
    [InlineData("web-bff", "orders.read", "history.read", "stock.read")]
    [InlineData("ordering", "stock.reserve")]
    [InlineData("fulfilment", "orders.cancel", "payments.charge")]
    [InlineData("payment")]
    public async Task A_service_gets_the_scopes_of_its_work_and_no_other(string client, params string[] expected)
    {
        var granted = new List<string>();
        foreach (var scope in Everything)
            if (await keycloak.AskAsync(client, ("grant_type", "client_credentials"), ("scope", scope)) is not null) granted.Add(scope);

        granted.ShouldBe(expected);
    }

    [Fact]
    public async Task The_token_of_a_customer_opens_the_shop_and_has_no_role()
    {
        var token = await keycloak.SignInAsync("lan", "shop-web");

        token.Typ.ShouldBe("at+jwt");
        token.Audiences.ShouldBe(["web-bff", "ordering"], ignoreOrder: true);
        Roles(token).ShouldBeEmpty();
    }

    [Fact]
    public async Task The_BFF_turns_it_into_a_token_about_the_same_person_that_opens_one_service()
    {
        var lan = await keycloak.SignInAsync("lan", "shop-web");

        var exchanged = await keycloak.ExchangeAsync("web-bff", lan, "ordering", "orders.read");

        exchanged!.Subject.ShouldBe(lan.Subject);
        exchanged.Audiences.ShouldBe(["ordering"]);
        exchanged.GetClaim("azp").Value.ShouldBe("web-bff");
        exchanged.GetClaim("scope").Value.ShouldBe("orders.read");
        (await keycloak.ExchangeAsync("web-bff", lan, "payment", "payments.charge")).ShouldBeNull();
        (await keycloak.ExchangeAsync("fulfilment", lan, "ordering", "orders.cancel")).ShouldBeNull("the token was not made for Fulfilment");
    }

    /// <summary>The program of the staff may ask for the scope for anybody. What the person may do stands in the roles.</summary>
    [Theory]
    [InlineData("nam", "approver", "support")]
    [InlineData("hoa", "price-manager")]
    [InlineData("lan")]
    public async Task The_roles_of_the_staff_reach_the_token(string user, params string[] roles)
    {
        var token = await keycloak.SignInAsync(user, "back-office", "instalments.decide");

        token.Audiences.ShouldBe(["fulfilment"]);
        Roles(token).ShouldBe(roles, ignoreOrder: true);
    }

    private static IEnumerable<string> Roles(JsonWebToken token) => token.Claims.Where(c => c.Type == "roles").Select(c => c.Value);

    public sealed class Keycloak : IAsyncLifetime
    {
        private readonly HttpClient _http = new();
        private readonly IContainer _container = new ContainerBuilder("quay.io/keycloak/keycloak:26.8.4")
            .WithCommand("start-dev", "--import-realm")
            .WithResourceMapping(FilePath.Of("shopflow-realm.json"), DirectoryPath.Of("/opt/keycloak/data/import/"))
            .WithPortBinding(8080, assignRandomHostPort: true)
            .WithCreateParameterModifier(p => p.HostConfig!.Memory = 1024L * 1024 * 1024)
            .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(r => r.ForPort(8080).ForPath("/realms/shopflow")))
            .Build();

        public async ValueTask InitializeAsync() => await _container.StartAsync();

        public async Task<JsonWebToken> SignInAsync(string user, string client, string scope = "openid") =>
            (await AskAsync(client, ("grant_type", "password"), ("username", user), ("password", "demo"), ("scope", scope)))!;

        public Task<JsonWebToken?> ExchangeAsync(string client, JsonWebToken user, string audience, string scope) => AskAsync(client,
            ("grant_type", "urn:ietf:params:oauth:grant-type:token-exchange"), ("subject_token", user.EncodedToken),
            ("subject_token_type", "urn:ietf:params:oauth:token-type:access_token"), ("audience", audience), ("scope", scope));

        /// <summary>Null: refused.</summary>
        public async Task<JsonWebToken?> AskAsync(string client, params (string Name, string Value)[] fields)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"http://localhost:{_container.GetMappedPublicPort(8080)}/realms/shopflow/protocol/openid-connect/token")
            {
                Content = new FormUrlEncodedContent(fields.Select(f => KeyValuePair.Create(f.Name, f.Value))),
                Headers = { Authorization = new("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{client}:{client}-dev-secret"))) },
            };
            using var response = await _http.SendAsync(request, TestContext.Current.CancellationToken);
            if ((int)response.StatusCode >= 500) response.EnsureSuccessStatusCode();
            return response.IsSuccessStatusCode
                ? new JsonWebToken((await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken)).GetProperty("access_token").GetString()!)
                : null;
        }

        public async ValueTask DisposeAsync()
        {
            _http.Dispose();
            await _container.DisposeAsync();
        }
    }
}
