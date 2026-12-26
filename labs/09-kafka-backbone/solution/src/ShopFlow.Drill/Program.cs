using System.Globalization;
using Confluent.Kafka;
using ShopFlow.Drill;
using ShopFlow.Streaming;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
var options = args.Skip(1).Chunk(2).Where(p => p.Length == 2).ToDictionary(p => p[0].TrimStart('-'), p => p[1], StringComparer.OrdinalIgnoreCase);
string Option(string name, string otherwise) => options.GetValueOrDefault(name, otherwise);

var cluster = new Cluster(Environment.GetEnvironmentVariable("LAB09_KAFKA") ?? new FeedOptions().BootstrapServers);
using var admin = cluster.Admin();
var offsets = new GroupOffsets(admin, cluster.Servers);
var topic = Option("topic", OrdersTopic.Name);

switch (args.FirstOrDefault())
{
    case "topic":
        Console.WriteLine(await OrdersTopic.CreateAsync(admin, topic) ? $"created {topic}" : $"{topic} exists");
        await cluster.PrintTopicAsync(admin, topic);
        break;

    case "produce":     // history: every order is placed, paid and shipped within the last --days days
        var now = DateTimeOffset.UtcNow;
        var days = double.Parse(Option("days", "29"));
        cluster.Publish(topic, SampleOrders.Create(int.Parse(Option("orders", "20000")), now.AddDays(-days), now, prefix: $"SO{now:MMddHHmmss}"));
        break;

    case "lag":
        foreach (var p in await offsets.LagAsync(Option("group", "analytics.v1"), topic))
            Console.WriteLine($"partition {p.Partition}   next {p.Next,9:N0}   end {p.End,9:N0}   lag {p.Lag,9:N0}");
        break;

    case "replay":      // --from beginning | 2026-12-01 | 7d
        var from = Option("from", "beginning");
        DateTimeOffset? moment = from == "beginning" ? null
            : from.EndsWith('d') ? DateTimeOffset.UtcNow.AddDays(-double.Parse(from[..^1])) : DateTimeOffset.Parse(from, null, DateTimeStyles.AssumeUniversal);
        try { await offsets.ResetAsync(Option("group", "analytics.v1"), topic, moment); }
        catch (InvalidOperationException e) { Console.WriteLine($"REFUSED  {e.Message}"); return 1; }
        Console.WriteLine($"{Option("group", "analytics.v1")} will read {(await offsets.LagAsync(Option("group", "analytics.v1"), topic)).Sum(p => p.Lag):N0} events again");
        break;

    case "broker":      // --how kill | stop    --acks all | leader
        await new BrokerDrill(cluster).RunAsync(Option("how", "kill"), Option("acks", "all") == "all" ? Acks.All : Acks.Leader, Option("broker", "sf09-kafka-2"));
        break;

    case "crash":       // --commit after | before
        await new CrashDrill(cluster).RunAsync(Option("commit", "after") == "after" ? CommitMoment.AfterSaving : CommitMoment.BeforeSaving);
        break;

    case "hot-key":
        await new HotKeyDrill(cluster).RunAsync();
        break;

    case "grow":        // --to 9 | 12
        await new GrowDrill(cluster).RunAsync(int.Parse(Option("to", "9")));
        break;

    case "rebalance":   // --protocol range | cooperative | consumer
        await new RebalanceDrill(cluster).RunAsync(Option("protocol", "consumer"));
        break;

    default:
        Console.WriteLine("topic | produce | lag | replay | broker | crash | hot-key | grow | rebalance   (options: see Program.cs)");
        return 1;
}
return 0;
