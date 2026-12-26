using System.Diagnostics;
using System.Net.Http.Json;
using Avro;
using Confluent.Kafka;
using Confluent.SchemaRegistry;
using Microsoft.Extensions.Logging.Abstractions;
using ShopFlow.Streaming;

namespace ShopFlow.Drill;

/// <summary>The broker and the registry of docker-compose.yml, and a throw-away topic for each drill.</summary>
public sealed class Lab : IDisposable
{
    public string Servers { get; } = Environment.GetEnvironmentVariable("LAB10_KAFKA") ?? new ConsumerOptions().BootstrapServers;
    public string RegistryUrl { get; } = Environment.GetEnvironmentVariable("LAB10_REGISTRY") ?? new ConsumerOptions().Registry;
    public IAdminClient Admin { get; }
    public ISchemaRegistryClient Registry { get; }
    public HttpClient Http { get; }

    public Lab()
    {
        Admin = new AdminClientBuilder(new AdminClientConfig { BootstrapServers = Servers }).SetLogHandler((_, _) => { }).Build();
        Registry = new CachedSchemaRegistryClient(new SchemaRegistryConfig { Url = RegistryUrl });
        Http = new HttpClient { BaseAddress = new Uri(RegistryUrl.TrimEnd('/') + "/") };
    }

    public void Dispose() { Admin.Dispose(); Registry.Dispose(); Http.Dispose(); }

    /// <summary>A topic with version 1 registered, a group called "billing" and an empty folder. All gone afterwards.</summary>
    public async Task UsingTopicAsync(string name, Func<string, string, Task> work)
    {
        var topic = $"{name}-{DateTime.UtcNow:HHmmss}";
        var folder = Directory.CreateTempSubdirectory("lab10-drill-").FullName;
        await OrdersTopic.CreateAsync(Admin, topic, "billing");
        await RegisterAsync(topic, OrderSchemas.Text("order-event.v1.avsc"));
        try { await work(topic, folder); }
        finally
        {
            await Admin.DeleteTopicsAsync([topic, OrdersTopic.DeadLettersOf(topic, "billing")]);
            await Http.DeleteAsync($"subjects/{OrderSchemas.SubjectOf(topic)}");
            await Http.DeleteAsync($"subjects/{OrderSchemas.SubjectOf(topic)}?permanent=true");
            Directory.Delete(folder, recursive: true);
        }
    }

    public async Task RegisterAsync(string topic, string schema)
    {
        using var response = await Http.PostAsJsonAsync($"subjects/{OrderSchemas.SubjectOf(topic)}/versions", new { schema });
        if (!response.IsSuccessStatusCode) throw new InvalidOperationException(await response.Content.ReadAsStringAsync());
    }

    public async Task SetLevelAsync(string topic, string level) =>
        (await Http.PutAsJsonAsync($"config/{OrderSchemas.SubjectOf(topic)}", new { compatibility = level })).EnsureSuccessStatusCode();

    public OrderPublisher Publisher(string topic, RecordSchema schema) => new(Servers, Registry, topic, schema);

    public ConsumerOptions Options(string topic, OnPoison onPoison, string group = "billing") => new()
    {
        BootstrapServers = Servers, Registry = RegistryUrl, Topic = topic, GroupId = group, OnPoison = onPoison, RetryDelay = TimeSpan.FromMilliseconds(10),
    };

    public async Task<long> LagAsync(string topic, string group = "billing") => (await Admin.LagAsync(Servers, group, topic)).Sum(p => p.Lag);
    public async Task<long> EndAsync(string topic) => (await Admin.LagAsync(Servers, "nobody", topic)).Sum(p => p.End);
}

/// <summary>One consumer process and the platform around it: when it crashes, it is started again a second later.</summary>
public sealed class Deployment(Lab lab, ConsumerOptions options, RecordSchema schema, Ledger ledger) : IDisposable
{
    private readonly CancellationTokenSource _stop = new();
    private Task _loop = Task.CompletedTask;

    public int Crashes { get; private set; }
    public string? LastError { get; private set; }

    public Deployment Start()
    {
        _loop = Task.Run(async () =>
        {
            while (!_stop.IsCancellationRequested)
            {
                using var deadLetters = new DeadLetters(options.BootstrapServers, options.Topic, options.GroupId);
                using var consumer = new OrderConsumer(options, new OrderReader(lab.Registry, schema), ledger, deadLetters, NullLogger<OrderConsumer>.Instance);
                await consumer.StartAsync(CancellationToken.None);
                await Task.WhenAny(consumer.ExecuteTask!, Task.Delay(Timeout.Infinite, _stop.Token));
                if (consumer.ExecuteTask!.IsFaulted)
                {
                    Crashes++;
                    LastError = consumer.ExecuteTask.Exception!.InnerException!.Message;
                    await Task.WhenAny(Task.Delay(1_000, _stop.Token));
                }
                else await consumer.StopAsync(CancellationToken.None);
            }
        });
        return this;
    }

    public async Task StopAsync() { await _stop.CancelAsync(); await _loop; }
    public void Dispose() => _stop.Dispose();
}

/// <summary>Ordering: 500 events per second, three per order. The schema can be changed while it runs, like a deploy does.</summary>
public sealed class OrderingService(OrderPublisher publisher)
{
    public const int PerSecond = 500;
    private readonly CancellationTokenSource _stop = new();
    private volatile Tuple<OrderPublisher, bool>? _next;
    private Task _loop = Task.CompletedTask;

    public int Sent { get; private set; }

    public OrderingService Start()
    {
        _loop = Task.Run(async () =>
        {
            var clock = Stopwatch.StartNew();
            var (amount, abroad) = (new Money(0, "VND"), false);
            while (!_stop.IsCancellationRequested)
            {
                if (_next is { } next)
                {
                    // The old instance must be empty before the new one sends. Otherwise "paid" from the new one overtakes "placed" from the old one.
                    publisher.Flush();
                    ((publisher, abroad), _next) = (next, null);
                }
                for (var due = (int)(clock.Elapsed.TotalSeconds * PerSecond); Sent < due; Sent++)
                {
                    var (order, step) = (Sent / 3, Sent % 3 + 1);
                    if (step == 1) amount = abroad && order % 10 == 0 ? new Money(1_250, "SGD") : new Money(150_000, "VND");
                    await publisher.EnqueueAsync(new OrderEvent(Guid.CreateVersion7(), $"LIVE-{order:D7}", step, (OrderEventType)step,
                        amount.Currency == "VND" ? "VN" : "SG", amount, DateTimeOffset.UtcNow));
                }
                await Task.Delay(10);
            }
        });
        return this;
    }

    public void Deploy(OrderPublisher next, bool abroad) => _next = Tuple.Create(next, abroad);
    public async Task StopAsync() { await _stop.CancelAsync(); await _loop; }
}
