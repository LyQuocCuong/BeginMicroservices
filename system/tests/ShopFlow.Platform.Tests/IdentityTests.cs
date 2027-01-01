using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using ShopFlow.Tests;

namespace ShopFlow.Platform.Tests;

/// <summary>Who gets in, for every service and every endpoint (Lab 16). A new endpoint is checked without anybody writing a test for it.</summary>
public sealed class IdentityTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The whole list. Whoever opens one more endpoint to everybody has to write it down here, where a reviewer sees it.</summary>
    private static readonly string[] Open =
    [
        "/health/live", "/health/ready",
        "GET /products", "GET /products/{sku}", "POST /shopflow.catalog.v1.CatalogPrices/GetPrices",
    ];

    public static TheoryData<string> Services => [.. ServiceHosts.All.Select(row => row.Data).Where(name => name != "gateway")];

    [Theory, MemberData(nameof(Services))]
    public async Task Without_a_token_only_the_listed_endpoints_answer(string service)
    {
        using var host = ServiceHosts.Start(service);

        foreach (var (name, method, path, endpoint) in Endpoints(host))
        {
            endpoint.Metadata.GetMetadata<IAllowAnonymous>().ShouldBeNull($"{name} is open to everybody and not on the list");
            using var request = new HttpRequestMessage(method, path);
            (await host.Client.SendAsync(request, Ct)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized, name);
        }
    }

    /// <summary>The fallback policy accepts every token that is made for the service. That is a net to fall into, not a decision.</summary>
    [Theory, MemberData(nameof(Services))]
    public async Task A_token_without_a_scope_opens_nothing(string service)
    {
        using var host = ServiceHosts.Start(service).SignIn(scope: "");

        foreach (var (name, method, path, _) in Endpoints(host))
        {
            using var request = new HttpRequestMessage(method, path);
            (await host.Client.SendAsync(request, Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden, name);
        }
    }

    [Fact]
    public async Task A_token_for_another_service_is_worthless()
    {
        using var payment = ServiceHosts.Start("payment");
        payment.Client.DefaultRequestHeaders.Authorization = new("Bearer", TestIdentity.Token(audience: "ordering", scope: "payments.charge"));

        (await payment.Client.PutAsJsonAsync($"/payments/{Guid.NewGuid()}", new { amount = 1 }, Ct)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    /// <summary>The scope says which program is asking, the role says which person. Either of them alone is not enough.</summary>
    [Theory]
    [InlineData("fulfilment", "instalments.decide", "support")]
    [InlineData("fulfilment", "support.read", "approver")]
    [InlineData("catalog", "prices.write", "approver")]
    [InlineData("payment", "support.read", null)]
    public async Task The_staff_needs_the_right_program_and_the_right_role(string service, string scope, string? role)
    {
        using var host = ServiceHosts.Start(service).SignIn(scope, role);
        var answer = service switch
        {
            "fulfilment" => await host.Client.PostAsJsonAsync($"/orders/{Guid.NewGuid()}/decision", new { approved = true }, Ct),
            "catalog" => await host.Client.PutAsJsonAsync("/products/CASE/price", new { price = 1 }, Ct),
            _ => await host.Client.GetAsync($"/payments/{Guid.NewGuid()}", Ct),
        };

        answer.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task A_decision_that_does_not_say_yes_or_no_is_refused()
    {
        using var fulfilment = ServiceHosts.Start("fulfilment").SignIn("instalments.decide", "approver");

        (await fulfilment.Client.PostAsJsonAsync($"/orders/{Guid.NewGuid()}/decision", new { aproved = true }, Ct)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task The_BFF_asks_for_the_user_where_it_matters_and_for_itself_where_it_does_not()
    {
        var neighbours = new FakeNeighbours(address => new(HttpStatusCode.OK)
        {
            Content = JsonContent.Create<object>(address.Host == "ordering"
                ? new { id = Guid.NewGuid(), status = "Pending", total = 1, placedAt = DateTimeOffset.UtcNow, lines = new[] { new { sku = "CASE", quantity = 1, unitPrice = 1 } } }
                : Array.Empty<object>()),
        });
        using var bff = ServiceHosts.Start("web-bff", services => services.ReplaceNetwork(neighbours)).SignIn("pages.read", user: "minh");

        await bff.Client.GetAsync($"/web/orders/{Guid.NewGuid()}", Ct);

        neighbours.Requests.Select(r => (r.Address.Host, r.Token)).ShouldBe(
            [("ordering", "for minh to ordering: orders.read"), ("catalog", null), ("inventory", "own: stock.read")], ignoreOrder: true);
    }

    /// <summary>
    /// The service has started while Keycloak was away and has no keys. "401, sign in again" would be a lie. A request without a
    /// token still gets its 401.
    /// </summary>
    [Fact]
    public async Task Without_the_keys_of_Keycloak_the_answer_is_not_now()
    {
        using var ordering = ServiceHost.For<Ordering.OrderStore>(null, ("Auth:Authority", TestIdentity.Issuer));
        (await ordering.Client.GetAsync($"/orders/{Guid.NewGuid()}", Ct)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

        // Nobody is sent to a pod that is still warming up, and until then it is busy asking for the keys itself.
        var health = ordering.Services.GetRequiredService<HealthCheckService>();
        await Eventually.HoldsAsync(async () => (await health.CheckHealthAsync(check => check.Name == "warm-up", Ct)).Status.ShouldBe(HealthStatus.Healthy), Ct, seconds: 15);
        var answer = await ordering.SignIn("orders.read").Client.GetAsync($"/orders/{Guid.NewGuid()}", Ct);

        answer.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        answer.Headers.RetryAfter.ShouldNotBeNull();
    }

    private static IEnumerable<(string Name, HttpMethod Method, string Path, RouteEndpoint Endpoint)> Endpoints(ServiceHost host) =>
        from endpoint in host.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
        let pattern = "/" + endpoint.RoutePattern.RawText!.Trim('/')
        where !pattern.Contains("{unimplemented")   // gRPC: "no such method"
        let method = endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods[0]
        let name = $"{method} {pattern}".Trim()
        where !Open.Contains(name)
        select (name, new HttpMethod(method ?? "GET"), pattern.Replace("{id:guid}", Guid.NewGuid().ToString()).Replace("{orderId:guid}", Guid.NewGuid().ToString()).Replace("{sku}", "CASE")
            + (pattern == "/stock" ? "?skus=CASE" : ""), endpoint);
}
