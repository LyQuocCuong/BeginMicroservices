using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Confluent.Kafka;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using OpenTelemetry.Metrics;
using ShopFlow.Messaging;
using ShopFlow.Ordering;
using ShopFlow.Payment;
using Testcontainers.Kafka;
using Testcontainers.PostgreSql;

[assembly: AssemblyFixture(typeof(ShopFlow.Lab20.Tests.Infrastructure))]

namespace ShopFlow.Lab20.Tests;

/// <summary>One database server and one broker for the whole run, started when the first test asks. Every test gets a database and topics of its own.</summary>
public sealed class Infrastructure : IAsyncDisposable
{
    private readonly Lazy<Task<PostgreSqlContainer>> _postgres = new(async () =>
    {
        var container = new PostgreSqlBuilder("postgres:17-alpine").WithCommand("-c", "fsync=off", "-c", "max_connections=300").Build();
        await container.StartAsync();
        return container;
    });

    private readonly Lazy<Task<KafkaContainer>> _kafka = new(async () =>
    {
        var container = new KafkaBuilder("apache/kafka:4.4.0")
            .WithEnvironment("KAFKA_HEAP_OPTS", "-Xms256m -Xmx384m")
            .WithEnvironment("KAFKA_GROUP_CONSUMER_MIN_HEARTBEAT_INTERVAL_MS", "1000")
            .WithEnvironment("KAFKA_GROUP_CONSUMER_HEARTBEAT_INTERVAL_MS", "1000")
            .Build();
        await container.StartAsync();
        return container;
    });

    public async Task<string> KafkaAsync() => (await _kafka.Value).GetBootstrapAddress();

    public async Task<string> NewDatabaseAsync()
    {
        var server = (await _postgres.Value).GetConnectionString();
        var name = $"test_{Guid.NewGuid():N}";
        await using var connection = new NpgsqlConnection(server);
        await connection.OpenAsync();
        await using var create = new NpgsqlCommand($"create database {name}", connection);
        await create.ExecuteNonQueryAsync();
        return new NpgsqlConnectionStringBuilder(server) { Database = name, MaxPoolSize = 10 }.ConnectionString;
    }

    public async ValueTask DisposeAsync()
    {
        if (_postgres.IsValueCreated) await (await _postgres.Value).DisposeAsync();
        if (_kafka.IsValueCreated) await (await _kafka.Value).DisposeAsync();
    }
}

public static class Soon
{
    /// <summary>Asks again and again until the answer is good. Only a failing test waits that long.</summary>
    public static async Task<T> Async<T>(Func<T> ask, Func<T, bool> good, string wanted)
    {
        for (var tries = 0; tries < 300; tries++)
        {
            var answer = ask();
            if (good(answer)) return answer;
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }
        throw new TimeoutException($"Waited 15 s for {wanted}");
    }
}

/// <summary>Plays the neighbour on Kafka: hears a topic from the start, and says things with a trace of our choice.</summary>
public sealed class KafkaNeighbour(KafkaSettings kafka) : IDisposable
{
    private readonly IProducer<string, string> _producer = new ProducerBuilder<string, string>(new ProducerConfig { BootstrapServers = kafka.Servers }).Build();

    public async Task SayAsync<T>(string topic, string key, T message, string? traceParent)
    {
        var headers = new Headers();
        if (traceParent is not null) headers.Add("traceparent", Encoding.ASCII.GetBytes(traceParent));
        await _producer.ProduceAsync(kafka.Name(topic), new() { Key = key, Value = JsonSerializer.Serialize(message, JsonSerializerOptions.Web), Headers = headers });
    }

    /// <summary>The first message about this order, or null when there is none within the time.</summary>
    public async Task<(string Body, string? TraceParent)?> HearAsync(string topic, string key, TimeSpan? within = null) => await Task.Run<(string, string?)?>(() =>
    {
        using var consumer = new ConsumerBuilder<string, string>(new ConsumerConfig { BootstrapServers = kafka.Servers, GroupId = "unused", EnableAutoCommit = false }).Build();
        consumer.Assign(Enumerable.Range(0, Topics.Partitions).Select(p => new TopicPartitionOffset(kafka.Name(topic), p, Offset.Beginning)));
        for (var until = DateTime.UtcNow + (within ?? TimeSpan.FromSeconds(30)); DateTime.UtcNow < until;)
        {
            var next = consumer.Consume(TimeSpan.FromMilliseconds(100));
            if (next?.Message.Key != key) continue;
            return (next.Message.Value, next.Message.Headers.TryGetLastBytes("traceparent", out var bytes) ? Encoding.ASCII.GetString(bytes) : null);
        }
        return null;
    });

    public void Dispose() => _producer.Dispose();
}

/// <summary>A gRPC server by hand: it always has stock, and remembers which trace called.</summary>
public sealed class FakeInventory : IAsyncDisposable
{
    private readonly WebApplication _app;
    public string? TraceParent { get; private set; }
    public string Url => _app.Urls.Single();

    private FakeInventory()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(k => k.Listen(IPAddress.Loopback, 0, l => l.Protocols = HttpProtocols.Http2));
        _app = builder.Build();
        _app.Run(async http =>
        {
            TraceParent = http.Request.Headers["traceparent"];
            http.Response.ContentType = "application/grpc";
            await http.Response.Body.WriteAsync(new byte[] { 0, 0, 0, 0, 2, 0x08, 0x01 });     // one message of 2 bytes: reserved = true
            http.Response.AppendTrailer("grpc-status", "0");
        });
    }

    public static async Task<FakeInventory> StartAsync() { var fake = new FakeInventory(); await fake._app.StartAsync(); return fake; }
    public ValueTask DisposeAsync() => _app.DisposeAsync();
}

/// <summary>The real Ordering with a real database and a real Kafka. Only the neighbours are played by the test.</summary>
public sealed class OrderingHost : WebApplicationFactory<OrderingApp>
{
    private readonly string _database;
    private readonly KafkaSettings _kafka;
    public Recorder Recorder { get; } = new();
    public FakeInventory Inventory { get; }
    public KafkaNeighbour Neighbour { get; }
    public HttpClient Http { get; }

    private OrderingHost(string database, string servers, FakeInventory inventory)
    {
        (_database, _kafka, Inventory) = (database, new() { Servers = servers, Prefix = $"t{Guid.NewGuid():N}-" }, inventory);
        Neighbour = new(_kafka);
        Http = CreateDefaultClient();       // starts the service
    }

    public static async Task<OrderingHost> StartAsync(Infrastructure all)
    {
        var (database, kafka) = (all.NewDatabaseAsync(), all.KafkaAsync());
        return new(await database, await kafka, await FakeInventory.StartAsync());
    }

    protected override void ConfigureWebHost(IWebHostBuilder host) => host
        .UseSetting("ConnectionStrings:database", _database)
        .UseSetting("Kafka:Servers", _kafka.Servers).UseSetting("Kafka:Prefix", _kafka.Prefix)
        .UseSetting("Inventory:Url", Inventory.Url)
        .UseSetting("Orders:WaitingTooLong", "00:00:00")
        .WithoutCollector()
        .ConfigureTestServices(Recorder.ListenTo);

    /// <summary>Places an order the way a caller does that has a trace already. Returns the id of the order.</summary>
    public async Task<string> PlaceAsync(string trace, string method = "card")
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/orders") { Content = JsonContent.Create(new PlaceOrder("C-1042", "an@example.com", "TEA-01", 2, method)) };
        request.Headers.Add("traceparent", TestTrace.Parent(trace));
        using var response = await Http.SendAsync(request, TestContext.Current.CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<Order>())!.Id;
    }

    public async Task<Order> OrderAsync(string id) => (await Http.GetFromJsonAsync<Order>($"/orders/{id}"))!;

    public IReadOnlyList<Point> Metric(string name)
    {
        Services.GetRequiredService<MeterProvider>().ForceFlush();
        return [.. Recorder.Points.Where(p => p.Metric == name)];
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        Neighbour.Dispose();
        await Inventory.DisposeAsync();
    }
}

/// <summary>The real Payment. The bank is played by the test.</summary>
public sealed class PaymentHost : WebApplicationFactory<PaymentApp>
{
    private readonly KafkaSettings _kafka;
    private readonly WebApplication _bank;
    public Recorder Recorder { get; } = new();
    public KafkaNeighbour Neighbour { get; }

    private PaymentHost(string servers, WebApplication bank)
    {
        (_kafka, _bank) = (new() { Servers = servers, Prefix = $"t{Guid.NewGuid():N}-" }, bank);
        Neighbour = new(_kafka);
        CreateDefaultClient().Dispose();
    }

    public static async Task<PaymentHost> StartAsync(Infrastructure all, HttpStatusCode code, string answer)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(k => k.Listen(IPAddress.Loopback, 0));
        var bank = builder.Build();
        bank.MapPost("/charges", () => Results.Text(answer, "application/json", statusCode: (int)code));
        await bank.StartAsync();
        return new(await all.KafkaAsync(), bank);
    }

    protected override void ConfigureWebHost(IWebHostBuilder host) => host
        .UseSetting("Kafka:Servers", _kafka.Servers).UseSetting("Kafka:Prefix", _kafka.Prefix)
        .UseSetting("Bank:Url", _bank.Urls.Single())
        .WithoutCollector()
        .ConfigureTestServices(Recorder.ListenTo);

    public override async ValueTask DisposeAsync() { await base.DisposeAsync(); Neighbour.Dispose(); await _bank.DisposeAsync(); }
}

public static class TestSettings
{
    /// <summary>Nobody listens there, and the service must not care. Without the short timeout, every shutdown tries for 10 s.</summary>
    public static IWebHostBuilder WithoutCollector(this IWebHostBuilder host) => host
        .UseSetting("OTEL_EXPORTER_OTLP_ENDPOINT", "http://localhost:1").UseSetting("OTEL_EXPORTER_OTLP_TIMEOUT", "200")
        .UseSetting("Logging:Console:LogLevel:Default", "None");
}

public static class TestTrace
{
    public static string New() => System.Diagnostics.ActivityTraceId.CreateRandom().ToHexString();
    public static string Parent(string trace) => $"00-{trace}-00000000000000aa-01";
}
