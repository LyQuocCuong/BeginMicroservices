using System.Net;
using System.Net.Http.Json;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using OpenFga.Sdk.Client;
using ShopFlow.Access;
using ShopFlow.Lab17.Tests;
using ShopFlow.Ordering;
using ShopFlow.Staff;
using Testcontainers.PostgreSql;

[assembly: AssemblyFixture(typeof(LabFixture))]
[assembly: Xunit.v3.Parallelization(Mode = Xunit.Sdk.ParallelMode.None)]   // one Staff, one outbox

namespace ShopFlow.Lab17.Tests;

/// <summary>A real OpenFGA with the model of this lab, a real PostgreSQL, and the two services in this process.</summary>
public sealed class LabFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:18.6").WithCreateParameterModifier(p => p.HostConfig!.Memory = 512L * 1024 * 1024).Build();
    private readonly IContainer _openFga = OpenFga().Build();
    private readonly IContainer _cachingOpenFga = OpenFga()
        .WithEnvironment("OPENFGA_CHECK_QUERY_CACHE_ENABLED", "true").WithEnvironment("OPENFGA_CHECK_QUERY_CACHE_TTL", "300s").Build();

    private static ContainerBuilder OpenFga() => new ContainerBuilder("openfga/openfga:v1.23.1").WithCommand("run").WithEnvironment("OPENFGA_LOG_LEVEL", "error").WithPortBinding(8080, assignRandomHostPort: true)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(r => r.ForPort(8080).ForPath("/healthz")));

    private readonly List<IAsyncDisposable> _started = [];
    private static HttpClient Web { get; } = new();
    public string ApiUrl => Url(_openFga);
    public string CachingApiUrl => Url(_cachingOpenFga);
    public string Model { get; private set; } = "";
    public WebApplicationFactory<StaffBook> Staff { get; private set; } = null!;
    public WebApplicationFactory<OrderBook> Ordering { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        var model = FgaAsync("model", "transform", "--file", "/model/model.fga");
        await Task.WhenAll(_postgres.StartAsync(), _openFga.StartAsync(), _cachingOpenFga.StartAsync(), model);
        Model = (await model).Output;
        await _postgres.ExecScriptAsync("create database staff;");
        await _postgres.ExecScriptAsync("create database ordering;");
        await Stores.PublishAsync(Web, ApiUrl, "shopflow", Model);
        Staff = Start<StaffBook>("staff");
        Ordering = Start<OrderBook>("ordering");
        await SyncAsync();
    }

    /// <summary>Runs the fga command line tool on the model of this folder.</summary>
    public static async Task<(long Code, string Output, string Error)> FgaAsync(params string[] arguments)
    {
        await using var fga = new ContainerBuilder("openfga/cli:v0.9.0").WithCommand(arguments)
            .WithResourceMapping(FilePath.Of("openfga/model.fga"), DirectoryPath.Of("/model/")).WithResourceMapping(FilePath.Of("openfga/model.tests.fga.yaml"), DirectoryPath.Of("/model/")).Build();
        await fga.StartAsync();
        var code = await fga.GetExitCodeAsync();
        var (output, error) = await fga.GetLogsAsync(timestampsEnabled: false);
        return (code, output, error);
    }

    /// <summary>A service with its own clock, its own cache and its own line to OpenFGA, which can be cut.</summary>
    public WebApplicationFactory<T> Start<T>(string database, TimeProvider? clock = null, Line? line = null, string? apiUrl = null) where T : class
    {
        var factory = new WebApplicationFactory<T>().WithWebHostBuilder(host => host
            .UseSetting("ConnectionStrings:Database", _postgres.GetConnectionString().Replace("Database=postgres", $"Database={database}"))
            .UseSetting("Access:ApiUrl", apiUrl ?? ApiUrl).UseSetting("Access:Timeout", "00:00:10").UseSetting("Sync:Automatic", "false")
            .ConfigureTestServices(services =>
            {
                if (clock is not null) services.AddSingleton(clock);
                if (line is not null) services.AddHttpClient(nameof(AccessClient)).AddHttpMessageHandler(() => line);
            }));
        _started.Add(factory);
        return factory;
    }

    /// <summary>In the tests the sync runs when we say so: no waiting, no luck.</summary>
    public async Task SyncAsync()
    {
        while (await Staff.Services.GetRequiredService<RelationSync>().RunOnceAsync(TestContext.Current.CancellationToken) > 0) { }
    }

    public async Task GiveAsync(string person, string job, string place, DateTimeOffset? until = null)
    {
        (await GrantAsync("quan", person, job, place, until)).ShouldBe(HttpStatusCode.Accepted);
        await SyncAsync();
    }

    public async Task TakeAsync(string person, string job, string place)
    {
        (await RevokeAsync(person, job, place)).ShouldBe(HttpStatusCode.Accepted);
        await SyncAsync();
    }

    public async Task<HttpStatusCode> GrantAsync(string by, string person, string job, string place, DateTimeOffset? until = null) =>
        (await Staff.As(by).PostAsJsonAsync("/assignments", new { person, job, place, until }, TestContext.Current.CancellationToken)).StatusCode;

    public async Task<HttpStatusCode> RevokeAsync(string person, string job, string place) =>
        (await Staff.As("quan").DeleteAsync($"/assignments?person={person}&job={job}&place={place}", TestContext.Current.CancellationToken)).StatusCode;

    public Task ExecuteAsync(string sql) => Staff.Services.GetRequiredService<Npgsql.NpgsqlDataSource>().CreateCommand(sql).ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
    public Task<OpenFgaClient> OpenAsync() => Stores.OpenAsync(Web, ApiUrl, "shopflow");
    public Task<OpenFgaClient> PublishAsync(string apiUrl, string store) => Stores.PublishAsync(Web, apiUrl, store, Model);

    private static string Url(IContainer container) => $"http://{container.Hostname}:{container.GetMappedPublicPort(8080)}";

    public async ValueTask DisposeAsync()
    {
        foreach (var one in _started) await one.DisposeAsync();
        await Task.WhenAll(_postgres.DisposeAsync().AsTask(), _openFga.DisposeAsync().AsTask(), _cachingOpenFga.DisposeAsync().AsTask());
    }
}

/// <summary>The cable to OpenFGA.</summary>
public sealed class Line : DelegatingHandler
{
    public bool Cut { get; set; }
    public int Questions { get; private set; }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Questions++;
        return Cut ? throw new HttpRequestException("The cable is cut") : base.SendAsync(request, ct);
    }
}

public static class Requests
{
    // Seeded orders: 5, 10, 15 … leave from Hanoi, 3, 8, 13 … from Saigon. 1353 leaves from Saigon and was bought by Thanh Cong.
    public const long Hanoi = 10, Saigon = 13, ThanhCong = 1353;

    public static HttpClient As<T>(this WebApplicationFactory<T> service, string user) where T : class
    {
        var client = service.CreateClient();
        client.DefaultRequestHeaders.Add("X-User", user);
        return client;
    }

    public static async Task<HttpStatusCode> SeeAsync(this WebApplicationFactory<OrderBook> ordering, string user, long order) =>
        (await ordering.As(user).GetAsync($"/orders/{order}", TestContext.Current.CancellationToken)).StatusCode;

    public static async Task<HttpStatusCode> CancelAsync(this WebApplicationFactory<OrderBook> ordering, string user, long order) =>
        (await ordering.As(user).PostAsync($"/orders/{order}/cancel", null, TestContext.Current.CancellationToken)).StatusCode;

    public static async Task<Order[]> ListAsync(this WebApplicationFactory<OrderBook> ordering, string user, string query = "") =>
        (await ordering.As(user).GetFromJsonAsync<Order[]>($"/orders{query}", TestContext.Current.CancellationToken))!;
}
