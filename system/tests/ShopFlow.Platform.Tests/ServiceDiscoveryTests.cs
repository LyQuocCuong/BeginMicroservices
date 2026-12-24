using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;

namespace ShopFlow.Platform.Tests;

/// <summary>Ordering knows the NAMES of its neighbours. The address comes from the environment, so it can change per environment.</summary>
public sealed class ServiceDiscoveryTests
{
    [Fact]
    public async Task Ordering_calls_catalog_at_the_address_the_environment_gives()
    {
        var calls = new AddressRecorder();
        using var ordering = ServiceHosts.Start("ordering", services =>
        {
            // What the AppHost does with the variable services__catalog__http__0.
            services.AddSingleton<IConfiguration>(new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["services:catalog:http:0"] = "http://catalog.staging.test:8080" })
                .Build());
            services.ConfigureAll<HttpClientFactoryOptions>(options =>
                options.HttpMessageHandlerBuilderActions.Add(handler => handler.PrimaryHandler = calls));
        });

        await ordering.Client.PostAsJsonAsync("/orders", new { sku = "CASE", quantity = 1 }, TestContext.Current.CancellationToken);

        calls.Addresses.ShouldBe(["catalog.staging.test:8080"]);
    }

    private sealed class AddressRecorder : HttpMessageHandler
    {
        public ConcurrentQueue<string> Addresses { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Addresses.Enqueue(request.RequestUri!.Authority);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }
}
