using System.Globalization;
using System.Text;
using Confluent.Kafka;
using ShopFlow.Drill;
using ShopFlow.Streaming;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
var options = args.Skip(1).Chunk(2).Where(p => p.Length == 2).ToDictionary(p => p[0].TrimStart('-'), p => p[1], StringComparer.OrdinalIgnoreCase);
string Option(string name, string otherwise) => options.GetValueOrDefault(name, otherwise);

using var lab = new Lab();
var topic = OrdersTopic.Name;
var group = Option("group", new ConsumerOptions().GroupId);

switch (args.FirstOrDefault())
{
    // --- by hand, on the topic orders.v1 ---
    case "topic":
        await OrdersTopic.CreateAsync(lab.Admin, topic, group);
        Console.WriteLine($"{topic} and {OrdersTopic.DeadLettersOf(topic, group)} exist");
        break;

    case "produce":         // --version 1 | 2    --orders 1000    --abroad 10 (every 10th order in SGD)    --garbage 1 (events that are not Avro)
        using (var publisher = lab.Publisher(topic, OrderSchemas.Version(int.Parse(Option("version", "1")))))
        {
            var events = SampleOrders.Create(int.Parse(Option("orders", "1000")), int.Parse(Option("abroad", "0")), $"SO{DateTime.Now:MMddHHmmss}").ToArray();
            foreach (var e in events) await publisher.EnqueueAsync(e);
            publisher.Flush();
            var garbage = int.Parse(Option("garbage", "0"));
            for (var i = 0; i < garbage; i++) await publisher.PublishRawAsync(events[i].OrderId, Encoding.UTF8.GetBytes($$"""{"orderId":"{{events[i].OrderId}}"}"""));
            Console.WriteLine($"{events.Length:N0} events and {garbage} pieces of garbage stored in {topic}");
        }
        break;

    case "lag":
        foreach (var p in await lab.Admin.LagAsync(lab.Servers, group, topic)) Console.WriteLine($"partition {p.Partition}   next {p.Next,9:N0}   end {p.End,9:N0}   lag {p.Lag,9:N0}");
        break;

    case "dead-letters":
        var letters = OrdersTopic.DeadLettersOf(topic, group);
        using (var consumer = new ConsumerBuilder<string, byte[]>(new ConsumerConfig { BootstrapServers = lab.Servers, GroupId = "drill-reader", EnableAutoCommit = false }).Build())
        {
            var left = await lab.EndAsync(letters);
            consumer.Assign(Enumerable.Range(0, OrdersTopic.Partitions).Select(p => new TopicPartitionOffset(letters, p, Offset.Beginning)));
            for (; left > 0; left--)
            {
                var letter = consumer.Consume();
                string Header(string name) => Encoding.UTF8.GetString(letter.Message.Headers.GetLastBytes(name));
                Console.WriteLine($"{letter.Message.Key}   from partition {Header("dlq.partition")} offset {Header("dlq.offset")}   {Header("dlq.reason")}: {Header("dlq.message")}");
            }
        }
        break;

    // --- drills: each one uses a topic of its own and removes it ---
    case "matrix": await new MatrixDrill(lab).RunAsync(); break;
    case "migrate": await new MigrateDrill(lab).RunAsync(Option("first", "consumers") == "consumers"); break;       // --first consumers | producer
    case "stuck": await new StuckDrill(lab).RunAsync(Option("bad", "all") == "all"); break;                         // --bad all | one
    case "poison":
        await new PoisonDrill(lab).RunAsync(OnPoison.DeadLetter);
        await new PoisonDrill(lab).RunAsync(OnPoison.ParkOrder);
        break;
    case "sizes": await new SizeDrill(lab).RunAsync(); break;

    default:
        Console.WriteLine("topic | produce | lag | dead-letters | matrix | migrate | stuck | poison | sizes   (options: see Program.cs)");
        return 1;
}
return 0;
