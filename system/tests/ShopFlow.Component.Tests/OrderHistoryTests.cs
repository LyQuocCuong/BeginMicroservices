using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Confluent.Kafka;
using Confluent.Kafka.Admin;
using MongoDB.Driver;
using ShopFlow.OrderHistory;
using ShopFlow.ServiceDefaults.Telemetry;
using ShopFlow.Tests;

namespace ShopFlow.Component.Tests;

/// <summary>The real service between a real Kafka and a real MongoDB (Labs 09, 10, 12).</summary>
public sealed class OrderHistoryTests(Stores stores) : IAsyncLifetime
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly string _id = Guid.NewGuid().ToString("N")[..12];
    private IProducer<string, byte[]> _producer = null!;
    private string Topic => $"orders-{_id}";

    public async ValueTask InitializeAsync()
    {
        _producer = new ProducerBuilder<string, byte[]>(new ProducerConfig { BootstrapServers = stores.Kafka.GetBootstrapAddress(), Acks = Acks.All }).Build();
        using var admin = new DependentAdminClientBuilder(_producer.Handle).Build();
        await admin.CreateTopicsAsync([new TopicSpecification { Name = Topic, NumPartitions = 6, ReplicationFactor = 1 }]);
    }

    public ValueTask DisposeAsync() { _producer.Dispose(); return default; }

    [Fact]
    public async Task Events_that_come_twice_or_in_the_wrong_order_end_in_the_same_order()
    {
        using var history = await StartAsync();
        var (late, twice) = (Guid.NewGuid(), Guid.NewGuid());

        await PublishAsync(Event(late, 3, "Cancelled"), Event(twice, 1, "Pending"), Event(twice, 2, "Confirmed"));
        await CaughtUpAsync(history);
        await PublishAsync(Event(late, 1, "Pending"), Event(late, 2, "Confirmed"), Event(twice, 1, "Pending"), Event(twice, 2, "Confirmed"));
        await CaughtUpAsync(history);

        (await OrdersAsync(history)).ShouldBe([(late, 3, "Cancelled"), (twice, 2, "Confirmed")], ignoreOrder: true);
    }

    [Fact]
    public async Task A_message_nobody_can_read_is_put_aside_and_the_orders_behind_it_arrive()
    {
        using var history = await StartAsync();
        var order = Guid.NewGuid();
        var key = order.ToString();   // one key: all of them wait in the same partition

        await PublishAsync(
            (key, "this is not JSON"u8.ToArray()),
            (key, JsonSerializer.SerializeToUtf8Bytes(new { type = OrderChanged.EventType, data = new { orderId = order, version = 1 } })),   // fields are missing
            (key, JsonSerializer.SerializeToUtf8Bytes(new { type = "com.shopflow.ordering.order-changed.v2", data = new { } })),
            Event(order, 1, "Pending"));
        await CaughtUpAsync(history);

        (await OrdersAsync(history)).ShouldBe([(order, 1, "Pending")]);
        (await GenerationAsync(history, "v1")).GetProperty("unreadable").GetInt32().ShouldBe(3);
    }

    [Fact]
    public async Task A_customer_who_has_just_ordered_is_told_when_the_history_is_behind()
    {
        using var history = await StartAsync();
        var order = Guid.NewGuid();
        await PublishAsync(Event(order, 1, "Pending"));
        await CaughtUpAsync(history);

        (await AskAsync(history, order, version: 1)).GetProperty("behind").GetBoolean().ShouldBeFalse();
        var behind = await AskAsync(history, order, version: 2);
        behind.GetProperty("behind").GetBoolean().ShouldBeTrue();
        behind.GetProperty("orders").GetArrayLength().ShouldBe(1);   // what is known is shown

        await PublishAsync(Event(order, 2, "Confirmed"));
        await Eventually.HoldsAsync(async () => (await AskAsync(history, order, version: 2)).GetProperty("behind").GetBoolean().ShouldBeFalse(), Ct);
    }

    /// <summary>How a projection is changed: build the next one beside the old one, compare, switch.</summary>
    [Fact]
    public async Task A_new_generation_is_built_from_the_log_while_the_old_one_is_shown()
    {
        var events = Enumerable.Range(0, 50).Select(_ => Guid.NewGuid()).SelectMany(id => new[] { Event(id, 1, "Pending"), Event(id, 2, "Confirmed") }).ToArray();
        IReadOnlyList<(Guid, int, string)> before;
        using (var history = await StartAsync())
        {
            await PublishAsync(events);
            await CaughtUpAsync(history);
            before = await OrdersAsync(history);
        }
        before.Count.ShouldBe(50);

        using (var history = await StartAsync(("ReadModel:Build", "v1,v2")))
        {
            await CaughtUpAsync(history, "v2");
            (await GenerationAsync(history, "v2")).GetProperty("orders").GetInt32().ShouldBe(50);
            (await OrdersAsync(history)).ShouldBe(before);
        }

        using var switched = await StartAsync(("ReadModel:Build", "v2"), ("ReadModel:Show", "v2"));
        (await OrdersAsync(switched)).ShouldBe(before);
    }

    /// <summary>Longer than the session timeout, and in the middle of the work: the broker has given our partitions away when it is back.</summary>
    [Fact]
    public async Task After_a_long_silence_of_Kafka_the_history_catches_up_by_itself()
    {
        using var history = await StartAsync();
        var orders = Enumerable.Range(0, 2000).Select(_ => Guid.NewGuid()).ToList();
        var publishing = Task.Run(async () =>
        {
            foreach (var some in orders.Chunk(10)) { await PublishAsync([.. some.Select(id => Event(id, 1, "Pending"))]); await Task.Delay(5, Ct); }
        }, Ct);
        await Eventually.HoldsAsync(async () => (await OrdersAsync(history)).ShouldNotBeEmpty(), Ct);

        await stores.Kafka.PauseAsync(Ct);
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(9), Ct);
            (await history.Client.GetAsync("/health/ready", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);   // it still answers from MongoDB
            (await OrdersAsync(history)).ShouldNotBeEmpty();
        }
        finally { await stores.Kafka.UnpauseAsync(CancellationToken.None); }

        await publishing;
        await Eventually.HoldsAsync(async () => (await GenerationAsync(history, "v1")).GetProperty("orders").GetInt32().ShouldBe(orders.Count), Ct);
    }

    [Fact]
    public async Task While_MongoDB_is_frozen_the_answer_is_a_clean_error_and_nothing_is_lost()
    {
        using var history = await StartAsync();
        var (first, second) = (Guid.NewGuid(), Guid.NewGuid());
        await PublishAsync(Event(first, 1, "Pending"));
        await CaughtUpAsync(history);

        await stores.Mongo.PauseAsync(Ct);
        try
        {
            await PublishAsync(Event(second, 1, "Pending"));
            var answer = await history.Client.GetAsync("/my/orders", Ct);
            answer.StatusCode.ShouldBeOneOf(HttpStatusCode.ServiceUnavailable, HttpStatusCode.GatewayTimeout);
            (await history.Client.GetAsync("/health/ready", Ct)).StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        }
        finally { await stores.Mongo.UnpauseAsync(CancellationToken.None); }

        await Eventually.HoldsAsync(async () => (await OrdersAsync(history)).Select(o => o.Id).ShouldBe([first, second], ignoreOrder: true), Ct);
    }

    /// <summary>The trace of an order ends at Kafka; the batch that took it from there says which orders were in it (Lab 20).</summary>
    [Fact]
    public async Task The_batch_that_stored_an_order_has_a_link_to_its_trace()
    {
        var batches = new System.Collections.Concurrent.ConcurrentQueue<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = s => s.Name == ServiceTelemetry.SourceName, ActivityStopped = batches.Enqueue,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
        };
        ActivitySource.AddActivityListener(listener);
        using var history = await StartAsync();
        var trace = ActivityTraceId.CreateRandom().ToHexString();
        var (key, value) = Event(Guid.NewGuid(), 1, "Pending");

        await _producer.ProduceAsync(Topic, new Message<string, byte[]>
        {
            Key = key, Value = value, Headers = new Headers { { MessageTrace.Header, Encoding.ASCII.GetBytes($"00-{trace}-b7ad6b7169203331-01") } },
        }, Ct);
        await PublishAsync(Event(Guid.NewGuid(), 1, "Pending"));   // from before there were headers
        await CaughtUpAsync(history);

        batches.Where(b => b.DisplayName == $"process {Topic}").SelectMany(b => b.Links).Select(l => l.Context.TraceId.ToHexString()).ShouldBe([trace]);
    }

    /// <summary>For the alert HistoryBehind: MongoDB is away, and every other number of this service looks fine.</summary>
    [Fact]
    public async Task The_lag_is_a_metric()
    {
        using var measured = new Measurements();
        using var history = await StartAsync();
        await PublishAsync(Event(Guid.NewGuid(), 1, "Pending"));
        await CaughtUpAsync(history);
        await Eventually.HoldsAsync(() => { Lag().ShouldBe(0); return Task.CompletedTask; }, Ct);

        await stores.Mongo.PauseAsync(Ct);
        try
        {
            await PublishAsync(Event(Guid.NewGuid(), 1, "Pending"), Event(Guid.NewGuid(), 1, "Pending"));
            await Eventually.HoldsAsync(() => { Lag().ShouldBe(2); return Task.CompletedTask; }, Ct);
        }
        finally { await stores.Mongo.UnpauseAsync(CancellationToken.None); }

        long? Lag() => measured.Of(history.Services, LagMeter.MetricName, ("generation", "v1")) is [.., var last] ? last : null;
    }

    private Task<ServiceHost> StartAsync(params (string, string)[] settings) => ServiceHost.For<OrderFeed>(null,
        [("ConnectionStrings:kafka", stores.Kafka.GetBootstrapAddress()), ("ConnectionStrings:database", new MongoUrlBuilder(stores.Mongo.GetConnectionString()) { DatabaseName = $"test-{_id}" }.ToString()),
         ("ReadModel:Topic", Topic), .. settings]).SignIn("history.read support.read", "support", user: "C-1").ReadyAsync(Ct);

    private static (string Key, byte[] Value) Event(Guid order, int version, string status) => (order.ToString(), JsonSerializer.SerializeToUtf8Bytes(new
    {
        specversion = "1.0", id = Guid.NewGuid(), source = "ordering", type = OrderChanged.EventType, time = DateTimeOffset.UtcNow,
        data = new
        {
            orderId = order, version, customerId = "C-1", status, placedAt = DateTimeOffset.UnixEpoch, changedAt = DateTimeOffset.UnixEpoch.AddMinutes(version),
            currency = "VND", total = 250_000, lines = new[] { new { sku = "CASE", quantity = 1, unitPrice = 250_000 } },
            somethingNew = "from a later version of the contract",
        },
    }));

    private Task PublishAsync(params (string Key, byte[] Value)[] messages) =>
        Task.WhenAll(messages.Select(m => _producer.ProduceAsync(Topic, new Message<string, byte[]> { Key = m.Key, Value = m.Value }, Ct)));

    private static async Task<JsonElement> GenerationAsync(ServiceHost history, string name) =>
        (await history.Client.GetFromJsonAsync<JsonElement>("/status", Ct)).GetProperty("generations").EnumerateArray().Single(g => g.GetProperty("name").GetString() == name);

    private static Task CaughtUpAsync(ServiceHost history, string generation = "v1") => Eventually.HoldsAsync(async () =>
    {
        var lag = (await GenerationAsync(history, generation)).GetProperty("lag");
        lag.ValueKind.ShouldBe(JsonValueKind.Number);
        lag.GetInt64().ShouldBe(0);
    }, Ct);

    private static Task<JsonElement> AskAsync(ServiceHost history, Guid order, int version) =>
        history.Client.GetFromJsonAsync<JsonElement>($"/my/orders?orderId={order}&version={version}", Ct);

    private static async Task<IReadOnlyList<(Guid Id, int Version, string Status)>> OrdersAsync(ServiceHost history) =>
        [.. (await history.Client.GetFromJsonAsync<JsonElement>("/my/orders?take=100", Ct)).GetProperty("orders").EnumerateArray()
            .Select(o => (o.GetProperty("orderId").GetGuid(), o.GetProperty("version").GetInt32(), o.GetProperty("status").GetString()!))];
}
