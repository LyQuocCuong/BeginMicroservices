using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using ShopFlow.Ordering.Api;
using Testcontainers.PostgreSql;

[assembly: AssemblyFixture(typeof(ShopFlow.Lab04.Tests.PostgresFixture))]
[assembly: AssemblyFixture(typeof(ShopFlow.Lab04.Tests.ContractGate))]

namespace ShopFlow.Lab04.Tests;

/// <summary>One PostgreSQL server for the whole test run (needs Docker). Every test uses a customer of its own.</summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:17-alpine").WithDatabase("ordering").Build();

    public string ConnectionString => _container.GetConnectionString();

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync();
        await using var db = NpgsqlDataSource.Create(ConnectionString);
        await using var create = db.CreateCommand(Schema.Sql);   // once, before several API instances start at the same time
        await create.ExecuteNonQueryAsync();
    }

    public ValueTask DisposeAsync() => _container.DisposeAsync();
}

/// <summary>oasdiff in a container that stays up: the same image and the same rule file as check-contract.ps1.</summary>
public sealed class ContractGate : IAsyncLifetime
{
    private readonly IContainer _oasdiff = new ContainerBuilder("tufin/oasdiff:v1.46.0").WithEntrypoint("tail", "-f", "/dev/null").Build();

    public static string Published(string version) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "contracts", $"orders-{version}.json"));

    /// <summary>Exit code 0: old clients keep working. 1: the change must not be merged.</summary>
    public async Task<(long ExitCode, string Report)> CompareAsync(string published, string current, CancellationToken ct)
    {
        var folder = $"/work/{Guid.NewGuid():N}";
        await _oasdiff.CopyAsync(Encoding.UTF8.GetBytes(published), $"{folder}/published.json", ct: ct);
        await _oasdiff.CopyAsync(Encoding.UTF8.GetBytes(current), $"{folder}/current.json", ct: ct);
        await _oasdiff.CopyAsync(await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "contracts", ".oasdiff.yaml"), ct), $"{folder}/rules.yaml", ct: ct);
        var result = await _oasdiff.ExecAsync(
            ["oasdiff", "changelog", $"{folder}/published.json", $"{folder}/current.json", "--config", $"{folder}/rules.yaml"], ct);
        return (result.ExitCode ?? -1, result.Stdout + result.Stderr);
    }

    public async ValueTask InitializeAsync() => await _oasdiff.StartAsync();
    public ValueTask DisposeAsync() => _oasdiff.DisposeAsync();
}

/// <summary>The real API in memory, connected to the test database.</summary>
public sealed class OrderingApi(PostgresFixture postgres, params (string Key, string Value)[] settings) : WebApplicationFactory<Program>
{
    private readonly string _name = $"api-{Guid.NewGuid():N}";

    public FaultPoints Faults => Services.GetRequiredService<FaultPoints>();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:Ordering", $"{postgres.ConnectionString};Application Name={_name};Maximum Pool Size=30");
        builder.UseSetting("Logging:LogLevel:Default", "None");
        foreach (var (key, value) in settings) builder.UseSetting(key, value);
    }

    /// <summary>Returns when a request of THIS API waits for a lock that another request holds. Asks PostgreSQL, does not guess a time.</summary>
    public async Task SomebodyWaitsForALockAsync(CancellationToken ct)
    {
        var db = Services.GetRequiredService<NpgsqlDataSource>();
        for (var attempt = 0; attempt < 1000; attempt++)
        {
            await using var waiting = db.CreateCommand("SELECT count(*) FROM pg_stat_activity WHERE application_name = $1 AND wait_event_type = 'Lock'");
            waiting.Parameters.Add(new() { Value = _name });
            if (await waiting.ExecuteScalarAsync(ct) is > 0L) return;
            await Task.Delay(10, ct);
        }
        throw new TimeoutException("Nobody is waiting for a lock.");
    }
}

/// <summary>One customer with a phone.</summary>
public sealed class Phone(OrderingApi api, string? customer = null)
{
    private readonly HttpClient _http = api.CreateClient();

    public string Customer { get; } = customer ?? $"customer-{Guid.NewGuid():N}";

    public async Task<HttpResponseMessage> OrderAsync(string? key, int quantity = 1, string sku = "SKU-1", string version = "v2")
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/{version}/orders") { Content = JsonContent.Create(new { sku, quantity }) };
        request.Headers.Add("X-Customer-Id", Customer);
        if (key is not null) request.Headers.TryAddWithoutValidation("Idempotency-Key", key);
        return await _http.SendAsync(request, TestContext.Current.CancellationToken);
    }

    public async Task<HttpResponseMessage> GetAsync(string path)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Add("X-Customer-Id", Customer);
        return await _http.SendAsync(request, TestContext.Current.CancellationToken);
    }

    /// <summary>What is really in the database, whatever the API answered.</summary>
    public async Task<long> OrdersInDatabaseAsync()
    {
        await using var count = api.Services.GetRequiredService<NpgsqlDataSource>().CreateCommand("SELECT count(*) FROM orders WHERE customer_id = $1");
        count.Parameters.Add(new() { Value = Customer });
        return (long)(await count.ExecuteScalarAsync(TestContext.Current.CancellationToken))!;
    }

    /// <summary>Puts orders straight into the table: <paramref name="count"/> of them, one minute apart unless they share a timestamp.</summary>
    public async Task SeedAsync(int count, bool sameMoment = false)
    {
        await using var seed = api.Services.GetRequiredService<NpgsqlDataSource>().CreateCommand("""
            INSERT INTO orders (id, customer_id, sku, quantity, total_amount, currency, status, created_at)
            SELECT gen_random_uuid(), $1, 'SKU-3', 1, 89000, 'VND', 'Placed', now() - $3 * n * interval '1 minute' FROM generate_series(1, $2) n
            """);
        seed.Parameters.Add(new() { Value = Customer });
        seed.Parameters.Add(new() { Value = count });
        seed.Parameters.Add(new() { Value = sameMoment ? 0 : 1 });
        await seed.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
    }
}

public static class HttpExtensions
{
    public static async Task<JsonElement> JsonAsync(this HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    public static async Task<string> OrderIdAsync(this HttpResponseMessage response) => (await response.JsonAsync()).GetProperty("id").GetString()!;

    public static async Task<string> ProblemTypeAsync(this HttpResponseMessage response)
    {
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
        return (await response.JsonAsync()).GetProperty("type").GetString()!.Replace(Problems.Base, "");
    }
}
