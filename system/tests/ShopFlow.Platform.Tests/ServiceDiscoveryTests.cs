using System.Net;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ShopFlow.Tests;

namespace ShopFlow.Platform.Tests;

/// <summary>A service knows the NAMES of its neighbours. The address comes from the environment, so it can change per environment.</summary>
public sealed class ServiceDiscoveryTests
{
    [Fact]
    public async Task The_BFF_calls_ordering_at_the_address_the_environment_gives()
    {
        var neighbours = new FakeNeighbours(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
        using var bff = ServiceHosts.Start("web-bff", services =>
        {
            // What the AppHost does with the variable services__ordering__http__0.
            services.AddSingleton<IConfiguration>(new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["services:ordering:http:0"] = "http://ordering.staging.test:8080" })
                .Build());
            services.ReplaceNetwork(neighbours);
        }).SignIn("pages.read");

        await bff.Client.GetAsync($"/web/orders/{Guid.NewGuid()}", TestContext.Current.CancellationToken);

        neighbours.Requests.Select(r => r.Address.Authority).ShouldBe(["ordering.staging.test:8080"]);
    }
}
