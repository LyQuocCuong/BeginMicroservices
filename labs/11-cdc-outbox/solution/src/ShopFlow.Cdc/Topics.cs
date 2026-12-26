using Confluent.Kafka;
using Confluent.Kafka.Admin;

namespace ShopFlow.Cdc;

/// <summary>Topic names and settings, as decided in Lab 09. One broker here, so one replica.</summary>
public static class Topics
{
    public const string Orders = "orders.v1";           // the public contract: key = order id
    public const string Shipments = "shipments.v1";     // the public contract: key = order id
    public const int Partitions = 6;

    public static async Task CreateAsync(string servers, params string[] names)
    {
        using var admin = new AdminClientBuilder(new AdminClientConfig { BootstrapServers = servers }).Build();
        foreach (var name in names)
        {
            try { await admin.CreateTopicsAsync([new TopicSpecification { Name = name, NumPartitions = Partitions, ReplicationFactor = 1 }]); }
            catch (CreateTopicsException e) when (e.Results.All(r => r.Error.Code == ErrorCode.TopicAlreadyExists)) { }
            while (admin.GetMetadata(name, TimeSpan.FromSeconds(10)).Topics[0].Partitions.Count(p => p.Leader >= 0) != Partitions)
                await Task.Delay(50);
        }
    }

    public static ProducerConfig Producer(string servers) => new()
    {
        BootstrapServers = servers,
        Acks = Acks.All,
        EnableIdempotence = true,
        Partitioner = Partitioner.Murmur2Random,        // Debezium is a Java producer: only murmur2 puts an order in the same partition
        LingerMs = 5,
    };
}
