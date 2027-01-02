extern alias catalog;
extern alias inventory;
extern alias ordering;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using ShopFlow.Graph;
using ShopFlow.Subgraph;
using Testcontainers.PostgreSql;

[assembly: AssemblyFixture(typeof(ShopFlow.Lab34.Tests.GraphFixture))]
// The tests count SQL statements and switch services off, so they run one after the other.
[assembly: Xunit.v3.Parallelization(Mode = Xunit.Sdk.ParallelMode.None)]

namespace ShopFlow.Lab34.Tests;

/// <summary>The real graph: three services with a real database, composed by the real tool, behind the real gateway. Only the network is missing.</summary>
public sealed class GraphFixture : IAsyncLifetime
{
    public static readonly string[] Names = ["Catalog", "Ordering", "Inventory"];
    public static readonly string Solution = FindSolution();

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:18.7-alpine").WithUsername("shopflow").WithPassword("shopflow_dev")
        .WithResourceMapping(File.ReadAllBytes(Path.Combine(Solution, "..", "seed.sql")), FilePath.Of("/docker-entrypoint-initdb.d/seed.sql")).Build();
    private readonly string _work = Directory.CreateTempSubdirectory("sf34-").FullName;
    private readonly List<WebApplication> _apps = [];
    private readonly Network _network = new();
    private readonly Dictionary<string, Database> _databases = [];

    public HttpClient Gateway { get; private set; } = null!;

    /// <summary>Services that do not answer at the moment.</summary>
    public ConcurrentDictionary<string, bool> Down => _network.Down;

    public TrustedDocuments Documents { get; } = TrustedDocuments.Load(Path.Combine(Solution, "operations"));

    public async ValueTask InitializeAsync()
    {
        await Task.WhenAll(_postgres.StartAsync(), ComposeAsync());
        string Connection(string name) => $"Host={_postgres.Hostname};Port={_postgres.GetMappedPublicPort(5432)};Username=shopflow;Password=shopflow_dev;Database={name.ToLowerInvariant()}";

        for (var i = 0; i < Names.Length; i++)
        {
            var name = Names[i];
            var app = Service(name)([], builder =>
            {
                builder.WebHost.UseTestServer();
                builder.Configuration.AddInMemoryCollection([new("Database", Connection(name))]);
            });
            await app.StartAsync();
            _apps.Add(app);
            _databases[name] = app.Services.GetRequiredService<Database>();
            _network.Hosts[5341 + i] = (name, new HttpMessageInvoker(app.GetTestServer().CreateHandler()));
        }

        var gateway = GraphApp.Build([], builder =>
        {
            builder.WebHost.UseTestServer();
            builder.Configuration.AddInMemoryCollection(
            [
                new("Gateway", Path.Combine(_work, "gateway.far")), new("Operations", Path.Combine(Solution, "operations")), new("PartnerKeys:acme", "test-key"),
                .. Names.Select((name, i) => new KeyValuePair<string, string?>($"Services:{name.ToLowerInvariant()}:http:0", $"localhost:{5341 + i}")),
            ]);
            builder.Services.AddHttpClient("fusion").ConfigurePrimaryHttpMessageHandler(() => _network);
        });
        await gateway.StartAsync();
        _apps.Add(gateway);
        Gateway = gateway.GetTestClient();
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var app in _apps) await app.DisposeAsync();
        await _postgres.DisposeAsync();
        Directory.Delete(_work, recursive: true);
    }

    public Task<Reply> RunAsync(string document, object? variables = null, int? customer = 1)
    {
        var trusted = Documents.All.Single(d => $"{d.Client}/{d.Name}" == document);
        return SendAsync($"/graphql/persisted/{trusted.Id}/{trusted.Name}", new JsonObject { ["variables"] = Json(variables) }, customer, key: null);
    }

    public Task<Reply> AskAsync(string query, int? customer = 1, string? key = "test-key", string? cost = null) =>
        SendAsync("/graphql", new JsonObject { ["query"] = query }, customer, key, cost);

    public async Task<Reply> SendAsync(string url, JsonObject body, int? customer = 1, string? key = null, string? cost = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
        request.Headers.Accept.ParseAdd("application/graphql-response+json");
        if (customer is not null) request.Headers.Add("X-Customer-Id", customer.ToString());
        if (key is not null) request.Headers.Add("X-Partner-Key", key);
        if (cost is not null) request.Headers.Add("GraphQL-Cost", cost);
        var before = Names.Select(name => _databases[name].Statements).ToArray();
        using var response = await Gateway.SendAsync(request);
        var json = JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
        return new(response.StatusCode, json["data"], json["errors"]?.AsArray() ?? [], json["extensions"],
            new(Spent(0), Spent(1), Spent(2)));

        long Spent(int i) => _databases[Names[i]].Statements - before[i];
    }

    public static JsonNode Json(object? value) => System.Text.Json.JsonSerializer.SerializeToNode(value ?? new { })!;

    public static string SchemaFile(string name) => Path.Combine(Solution, "src", $"ShopFlow.{name}", "schema.graphqls");

    /// <summary>The schema as the code is now, not as the file says.</summary>
    public string ExportedSchema(string name) => File.ReadAllText(Path.Combine(_work, name, "schema.graphqls")).ReplaceLineEndings("\n");

    /// <summary>Composes the graph again, with one of the schemas changed. Returns what the tool says.</summary>
    public async Task<(bool Ok, string Output, string Archive)> ComposeWithAsync(string service, Func<string, string> change)
    {
        var directory = Path.Combine(_work, Guid.NewGuid().ToString("N"));
        foreach (var name in Names)
        {
            Directory.CreateDirectory(Path.Combine(directory, name));
            File.Copy(Path.Combine(_work, name, "schema-settings.json"), Path.Combine(directory, name, "schema-settings.json"));
            File.WriteAllText(Path.Combine(directory, name, "schema.graphqls"), name == service ? change(ExportedSchema(name)) : ExportedSchema(name));
        }
        var (code, output) = await NitroAsync(directory);
        return (code == 0, output, Path.Combine(directory, "gateway.far"));
    }

    private async Task ComposeAsync()
    {
        foreach (var name in Names)
        {
            var directory = Directory.CreateDirectory(Path.Combine(_work, name)).FullName;
            File.Copy(Path.Combine(Path.GetDirectoryName(SchemaFile(name))!, "schema-settings.json"), Path.Combine(directory, "schema-settings.json"));
            string[] export = ["schema", "export", "--output", Path.Combine(directory, "schema.graphqls")];
            await using var app = Service(name)(export, null);
            (await app.RunWithGraphQLCommandsAsync(export)).ShouldBe(0);
        }
        await RunAsync("tool restore");
        var (code, output) = await NitroAsync(_work);
        code.ShouldBe(0, output);
    }

    private static Task<(int, string)> NitroAsync(string directory) => RunAsync(
        $"nitro fusion compose {string.Join(' ', Names.Select(name => $"-f \"{Path.Combine(directory, name, "schema.graphqls")}\""))} -a \"{Path.Combine(directory, "gateway.far")}\"");

    private static async Task<(int, string)> RunAsync(string arguments)
    {
        using var process = Process.Start(new ProcessStartInfo("dotnet", arguments) { WorkingDirectory = Solution, RedirectStandardOutput = true, RedirectStandardError = true })!;
        var output = await Task.WhenAll(process.StandardOutput.ReadToEndAsync(), process.StandardError.ReadToEndAsync());
        await process.WaitForExitAsync();
        return (process.ExitCode, string.Concat(output));
    }

    private static Func<string[], Action<WebApplicationBuilder>?, WebApplication> Service(string name) => name switch
    {
        "Catalog" => catalog::ShopFlow.Catalog.CatalogApp.Build,
        "Ordering" => ordering::ShopFlow.Ordering.OrderingApp.Build,
        _ => inventory::ShopFlow.Inventory.InventoryApp.Build,
    };

    private static string FindSolution()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(directory.FullName, "ShopFlow.Lab34.slnx"))) directory = directory.Parent!;
        return directory.FullName;
    }

    private sealed class Network : HttpMessageHandler
    {
        public Dictionary<int, (string Name, HttpMessageInvoker Server)> Hosts { get; } = [];
        public ConcurrentDictionary<string, bool> Down { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var (name, server) = Hosts[request.RequestUri!.Port];
            return Down.ContainsKey(name) ? throw new HttpRequestException($"{name} is down (the test says so)") : server.SendAsync(request, ct);
        }
    }
}

public sealed record Statements(long Catalog, long Ordering, long Inventory);

public sealed record Reply(HttpStatusCode Status, JsonNode? Data, JsonArray Errors, JsonNode? Extensions, Statements Sql)
{
    public string? Code => Errors.FirstOrDefault()?["extensions"]?["code"]?.GetValue<string>();
}
