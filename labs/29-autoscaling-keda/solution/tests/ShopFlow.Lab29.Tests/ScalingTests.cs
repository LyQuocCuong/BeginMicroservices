using System.Diagnostics;
using Confluent.Kafka;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using ShopFlow.Shipping;

namespace ShopFlow.Lab29.Tests;

/// <summary>An autoscaler adds and removes pods all day. The orders must not notice.</summary>
public sealed class PodsComeAndGo(Broker broker) : PodTest(broker)
{
    [Fact]
    public async Task Pods_come_and_go_and_every_order_is_shipped_once()
    {
        Send(1, 4000);
        var first = await Start();
        await WaitFor(200);
        var second = await Start();
        var third = await Start();
        await WaitFor(1500);
        await Stop(first);
        await WaitFor(2500);
        await Stop(second);
        await WaitFor(4000);
        (await Count("times > 1")).ShouldBe(0, "a pod has to finish and commit what it has, before somebody else gets the partition");
    }
}

/// <summary>The autoscaler takes a pod away.</summary>
public sealed class APodLeaves(Broker broker) : PodTest(broker)
{
    [Fact]
    public async Task A_pod_that_leaves_hands_over_its_partitions_at_once()
    {
        var leaving = await Start();
        var staying = await Start();
        Send(1, 600);
        await WaitFor(600);
        await Stop(leaving);
        Send(601, 1200);
        var watch = Stopwatch.StartNew();
        await WaitFor(1200, seconds: 20, "Kafka still waits for the pod that is gone");
        watch.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(20));
    }
}

/// <summary>Not every pod gets the time to say goodbye.</summary>
public sealed class APodDies(Broker broker) : PodTest(broker)
{
    [Fact]
    public async Task An_order_that_was_read_but_not_saved_comes_again()
    {
        // The carrier needs longer than the 5 seconds after which Kafka's client commits on its own, and then the pod dies.
        Send(1, 40);
        var unlucky = await Start(carrier: TimeSpan.FromSeconds(8));
        await Task.Delay(TimeSpan.FromSeconds(7), Ct);
        await Broker.Sql(Database, "ALTER TABLE labels RENAME TO labels_away");
        await Should.ThrowAsync<Exception>(async () => await unlucky.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(20), Ct));
        (await Committed()).ShouldBe(0, "nothing is saved, so nothing is done");
        await Broker.Sql(Database, "ALTER TABLE labels_away RENAME TO labels");
        await Start();
        await WaitFor(40);
    }
}

/// <summary>Its own topic, group and database for each test. One class for each test, so that they run side by side.</summary>
public abstract class PodTest(Broker broker) : IAsyncLifetime
{
    private readonly string _name = $"orders-{Guid.NewGuid():N}";
    private readonly List<LabelPrinter> _pods = [];
    protected string Database { get; private set; } = "";
    protected static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await broker.CreateTopic(_name);
        Database = await broker.CreateDatabase(_name);
    }

    public async ValueTask DisposeAsync() { foreach (var pod in _pods) await Stop(pod); }

    protected async Task<LabelPrinter> Start(TimeSpan? carrier = null)
    {
        var options = new ShippingOptions { Kafka = broker.Kafka, Topic = _name, Group = _name, Database = Database, CarrierTime = carrier ?? TimeSpan.FromMilliseconds(5) };
        var pod = new LabelPrinter(Options.Create(options), NullLogger<LabelPrinter>.Instance);
        _pods.Add(pod);
        await pod.StartAsync(Ct);
        return pod;
    }

    protected static async Task Stop(LabelPrinter pod)
    {
        try { await pod.StopAsync(CancellationToken.None); } catch (Exception) { /* it had already failed, and the test knows */ }
        pod.Dispose();
    }

    protected void Send(int from, int to)
    {
        using var producer = new ProducerBuilder<string, string>(new ProducerConfig { BootstrapServers = broker.Kafka }).Build();
        for (var i = from; i <= to; i++) producer.Produce(_name, new() { Key = $"order-{i}", Value = "{}" });
        producer.Flush(Ct);
    }

    protected Task<long> Committed() => broker.Committed(_name, _name);

    protected async Task<long> Count(string which = "true") => (long)(await Broker.Sql(Database, $"SELECT count(*) FROM labels WHERE {which}"))!;

    protected async Task WaitFor(int orders, int seconds = 30, string? why = null)
    {
        var watch = Stopwatch.StartNew();
        while (await Count() is var done && done < orders)
        {
            watch.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(seconds), $"{done} of {orders} orders are shipped. {why}");
            await Task.Delay(100, Ct);
        }
    }
}
