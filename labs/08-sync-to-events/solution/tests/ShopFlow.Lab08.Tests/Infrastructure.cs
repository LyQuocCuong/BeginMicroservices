using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using RabbitMQ.Client;
using ShopFlow.Messaging;
using ShopFlow.Ordering;
using ShopFlow.Services;
using Testcontainers.PostgreSql;
using Testcontainers.RabbitMq;
using OrderPlaced = ShopFlow.Services.OrderPlaced;
using PlacedLine = ShopFlow.Services.PlacedLine;

namespace ShopFlow.Lab08.Tests;

/// <summary>One PostgreSQL and one RabbitMQ for all tests that need them (Docker). The other tests run without.</summary>
public sealed class Containers : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17-alpine").WithCommand("-c", "max_connections=400").Build();
    private readonly RabbitMqContainer _rabbit = new RabbitMqBuilder("rabbitmq:4.4-management").WithPortBinding(15672, assignRandomHostPort: true).Build();

    public string Postgres => _postgres.GetConnectionString();
    public string Rabbit => _rabbit.GetConnectionString().TrimEnd('/');

    /// <summary>A virtual host per test: its own exchanges and queues, nobody else's messages.</summary>
    public async Task<string> CreateVirtualHostAsync(string name)
    {
        using var management = new HttpClient();
        management.DefaultRequestHeaders.Authorization = new("Basic", Convert.ToBase64String(
            Encoding.ASCII.GetBytes($"{RabbitMqBuilder.DefaultUsername}:{RabbitMqBuilder.DefaultPassword}")));
        var api = $"http://{_rabbit.Hostname}:{_rabbit.GetMappedPublicPort(15672)}/api";
        (await management.PutAsync($"{api}/vhosts/{name}", new StringContent("{}", Encoding.UTF8, "application/json"))).EnsureSuccessStatusCode();
        return $"{Rabbit}/{name}";
    }

    public Task PauseBrokerAsync() => _rabbit.PauseAsync();
    public Task ResumeBrokerAsync() => _rabbit.UnpauseAsync();

    public async ValueTask InitializeAsync()
    {
        SimulatedDelay.Scale = 0;
        await Task.WhenAll(_postgres.StartAsync(), _rabbit.StartAsync());
    }

    public async ValueTask DisposeAsync()
    {
        await _postgres.DisposeAsync();
        await _rabbit.DisposeAsync();
    }
}

/// <summary>A clock the test can move.</summary>
public sealed class ManualClock : TimeProvider
{
    public TimeSpan Offset { get; set; }
    public override DateTimeOffset GetUtcNow() => DateTimeOffset.UtcNow + Offset;
}

/// <summary>A ShopFlow of its own for one test: real HTTP, own databases, own virtual host. Services start and stop like processes.</summary>
[Collection(OneAtATime.Name)]
public abstract class ShopTest(Containers containers) : IAsyncLifetime
{
    private readonly string _id = Guid.NewGuid().ToString("N")[..8];
    private readonly Dictionary<string, WebApplication> _running = [];
    private readonly Dictionary<string, int> _ports = [];
    private string _rabbit = "";

    protected static CancellationToken Ct => TestContext.Current.CancellationToken;
    protected Containers Containers { get; } = containers;
    protected ManualClock Clock { get; } = new();
    protected HttpClient Http { get; } = new() { Timeout = TimeSpan.FromSeconds(30) };

    protected T From<T>(string service) where T : notnull => _running[service].Services.GetRequiredService<T>();

    public async ValueTask InitializeAsync()
    {
        _rabbit = await Containers.CreateVirtualHostAsync(_id);
        foreach (var service in (string[])["ordering", "catalog", "inventory", .. Subscriber.All.Select(s => s.Role)]) _ports[service] = FreePort();
        await StartAsync(Services);
    }

    /// <summary>What runs when the test begins.</summary>
    protected virtual string[] Services => ["catalog", "inventory", "ordering"];

    protected Task StartAsync(params string[] services) => StartWithAsync([], services);

    protected async Task StartWithAsync(string[] options, params string[] services)
    {
        string[] args =
        [
            $"--Lab:PostgresServer={Containers.Postgres}", $"--Lab:Rabbit={_rabbit}", $"--Lab:DatabaseSuffix=_{_id}", "--Lab:HeartbeatSeconds=3600",
            .. _ports.Select(p => $"--Services:{p.Key}=http://127.0.0.1:{p.Value}"), .. options,
        ];
        foreach (var service in services)
        {
            var app = service == "ordering"
                ? await OrderingApp.BuildAsync(args, s => s.AddSingleton<TimeProvider>(Clock))
                : await ServiceApp.BuildAsync(service, args);
            app.Urls.Add($"http://127.0.0.1:{_ports[service]}");
            await app.StartAsync(Ct);
            _running.Add(service, app);
        }
        if (services.Contains("ordering") && _running.ContainsKey("catalog"))
            await EventuallyAsync(async () => (await From<PriceCopy>("ordering").ReadAsync(["SKU-001"], Ct)).Prices.Count.ShouldBe(1));
    }

    protected async Task StopAsync(string service)
    {
        _running.Remove(service, out var app);
        await app!.StopAsync(Ct);
        await app.DisposeAsync();
    }

    protected string Url(string service, string path) => $"http://127.0.0.1:{_ports[service]}{path}";

    protected async Task<HttpStatusCode> CheckoutAsync(CheckoutRequest request, string path = "/checkout") =>
        (await Http.PostAsJsonAsync(Url("ordering", path), request, Ct)).StatusCode;

    protected static CheckoutRequest Request(string sku = "SKU-001", int quantity = 1) => new(Guid.NewGuid(), "C-1", [new CheckoutLine(sku, quantity)]);

    protected Task<string?> StatusOfAsync(Guid order) => From<NpgsqlDataSource>("ordering").ScalarAsync<string>("SELECT status FROM orders WHERE id = $1", order);
    protected Task<long> RowsAsync(string service, Guid order) =>
        From<NpgsqlDataSource>(service).ScalarAsync<long>("SELECT count(*) FROM journal WHERE order_id = $1", order);

    /// <summary>Waits for a condition, not for a time: returns as soon as the assertion holds.</summary>
    protected static async Task EventuallyAsync(Func<Task> assertion)
    {
        var giveUp = DateTime.UtcNow.AddSeconds(30);
        while (true)
        {
            try { await assertion(); return; }
            catch (ShouldAssertException) when (DateTime.UtcNow < giveUp) { await Task.Delay(50, Ct); }
        }
    }

    protected async Task<IChannel> BrokerAsync()
    {
        _connection ??= await new ConnectionFactory { Uri = new Uri(_rabbit) }.CreateConnectionAsync(Ct);
        return await _connection.CreateChannelAsync(cancellationToken: Ct);
    }
    private IConnection? _connection;

    protected static OrderPlaced Placed(Guid order) => new(order, "C-1", DateTimeOffset.UtcNow, 100, [new PlacedLine("SKU-001", 1, 100)]);

    /// <summary>Puts an event on the exchange by hand; Ordering is not involved.</summary>
    protected async Task PublishOrderAsync(Guid order, Guid messageId)
    {
        await using var channel = await BrokerAsync();
        await PublishOrderAsync(channel, order, messageId);
    }

    protected static async Task PublishOrderAsync(IChannel channel, Guid order, Guid messageId)
    {
        var json = JsonSerializer.Serialize(new
        {
            specversion = "1.0", id = messageId, source = "ordering", type = "com.shopflow.ordering.order-placed.v1",
            time = DateTimeOffset.UtcNow, datacontenttype = "application/json", data = Placed(order),
        }, ShopFlowMessaging.Json);
        await channel.BasicPublishAsync("shopflow.orders", "order.placed", mandatory: true,
            new BasicProperties { ContentType = "application/json" }, Encoding.UTF8.GetBytes(json), Ct);
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var service in _running.Keys.ToList()) { await _running[service].StopAsync(CancellationToken.None); await _running[service].DisposeAsync(); }
        if (_connection is not null) await _connection.DisposeAsync();
        Http.Dispose();
        GC.SuppressFinalize(this);
    }

    private static int FreePort()
    {
        using var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}

/// <summary>The tests pause the broker and count calls: never two at a time.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class OneAtATime : ICollectionFixture<Containers> { public const string Name = "one at a time"; }
