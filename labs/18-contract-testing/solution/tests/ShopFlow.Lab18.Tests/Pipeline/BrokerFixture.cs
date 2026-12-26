using System.Text;
using System.Text.Json.Nodes;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using DotNet.Testcontainers.Networks;
using ShopFlow.Lab18.Tests.Catalog;
using ShopFlow.Pipeline;

namespace ShopFlow.Lab18.Tests.Pipeline;

/// <summary>A real broker and the real command line tool, both in containers, only for these tests.</summary>
public sealed class BrokerFixture : IAsyncLifetime
{
    private readonly INetwork network = new NetworkBuilder().Build();
    private readonly IContainer broker, cli;

    public BrokerFixture()
    {
        broker = new ContainerBuilder("pactfoundation/pact-broker:3.3.1-pactbroker2.125.0")
            .WithNetwork(network).WithNetworkAliases("broker").WithPortBinding(9292, true)
            .WithEnvironment("PACT_BROKER_DATABASE_URL", "sqlite:////tmp/broker.sqlite3").WithEnvironment("PACT_BROKER_LOG_LEVEL", "WARN")
            .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(r => r.ForPort(9292).ForPath("/diagnostic/status/heartbeat")))
            .Build();
        cli = new ContainerBuilder("pactfoundation/pact:1.0.1")
            .WithNetwork(network).WithEntrypoint("sleep").WithCommand("infinity")
            .WithEnvironment("PACT_BROKER_BASE_URL", "http://broker:9292").WithEnvironment("PACT_DO_NOT_TRACK", "true")
            .Build();
    }

    public Uri Url => new($"http://{broker.Hostname}:{broker.GetMappedPublicPort(9292)}");
    public async ValueTask InitializeAsync() { await network.CreateAsync(); await Task.WhenAll(broker.StartAsync(), cli.StartAsync()); }
    public async ValueTask DisposeAsync() { await cli.DisposeAsync(); await broker.DisposeAsync(); await network.DisposeAsync(); }

    public async Task<CliResult> Pact(params string[] arguments)
    {
        var result = await cli.ExecAsync(["pact", "broker", .. arguments]);
        return new((int)(result.ExitCode ?? -1), result.Stdout + result.Stderr);
    }

    /// <summary>Every test has its own Ordering and Catalog in the broker, so that the tests do not see each other.</summary>
    public Pair NewPair() => new(this, Guid.NewGuid().ToString("N")[..6]);

    public sealed class Pair(BrokerFixture broker, string id)
    {
        public string Ordering => $"Ordering {id}";
        public string Catalog => $"Catalog {id}";
        public Gate Gate { get; } = new(broker.Pact);

        public Task<(bool Deployed, string Answer)> DeployAsync(string service, string version) => Gate.DeployAsync(service, version, () => Task.CompletedTask);

        /// <summary>Hands in the contract of Ordering, changed the way a new version of Ordering would change it.</summary>
        public async Task PublishAsync(string version, Action<JsonObject>? change = null)
        {
            var pact = JsonNode.Parse(File.ReadAllText(Path.Combine(Pacts.Folder, "Ordering-Catalog.json")))!;
            pact["consumer"]!["name"] = Ordering;
            pact["provider"]!["name"] = Catalog;
            if (change is not null)
                foreach (var interaction in pact["interactions"]!.AsArray())
                    if (interaction!["response"]!["body"]?["content"] is JsonObject body) change(body);
            await broker.cli.CopyAsync(Encoding.UTF8.GetBytes(pact.ToJsonString()), $"/tmp/{id}.json");
            await Gate.PublishAsync(version, "main", $"/tmp/{id}.json");
        }

        /// <summary>The build of Catalog. Throws when it fails; the broker gets the results either way.</summary>
        public void Verify(string version, string? change = null) =>
            CatalogVerification.Verify(change, v => v.FromBroker(broker.Url, version, "main"), Catalog);
    }
}
