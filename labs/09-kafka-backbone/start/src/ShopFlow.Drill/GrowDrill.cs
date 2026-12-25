using Confluent.Kafka.Admin;
using ShopFlow.Streaming;

namespace ShopFlow.Drill;

/// <summary>Orders are placed and paid, then somebody adds partitions, then the orders are shipped.</summary>
public sealed class GrowDrill(Cluster cluster)
{
    public Task RunAsync(int partitions) => cluster.UsingTopicAsync("drill-grow", OrdersTopic.Partitions, async (topic, admin) =>
    {
        const int orders = 3_000;
        var events = SampleOrders.Create(orders, DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow).ToArray();
        cluster.Publish(topic, events.Where(e => e.Type != OrderEventType.OrderShipped));
        await admin.CreatePartitionsAsync([new PartitionsSpecification { Topic = topic, IncreaseTo = partitions }]);
        await OrdersTopic.UntilVisibleAsync(admin, topic, partitions);
        cluster.Publish(topic, events.Where(e => e.Type == OrderEventType.OrderShipped));

        var read = cluster.ReadAll(topic, partitions).Select(r => (Partition: r.Partition.Value, Event: OrderEvent.FromBytes(r.Message.Value))).ToArray();
        var split = read.GroupBy(r => r.Event.OrderId).Count(o => o.Select(r => r.Partition).Distinct().Count() > 1);
        var last = new Dictionary<string, int>();
        var wrong = new HashSet<string>();
        foreach (var (_, e) in read)
        {
            if (last.TryGetValue(e.OrderId, out var seen) && e.Sequence < seen) wrong.Add(e.OrderId);
            last[e.OrderId] = Math.Max(seen, e.Sequence);
        }
        Console.WriteLine($"{OrdersTopic.Partitions} -> {partitions} partitions: {split:N0} of {orders:N0} orders are now in two partitions ({100.0 * split / orders:F1}%)");
        Console.WriteLine($"one consumer that reads everything saw {wrong.Count:N0} orders in the wrong sequence");
    });
}
