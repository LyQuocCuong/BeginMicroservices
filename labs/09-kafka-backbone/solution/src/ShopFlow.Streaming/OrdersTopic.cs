using System.Globalization;
using Confluent.Kafka;
using Confluent.Kafka.Admin;

namespace ShopFlow.Streaming;

/// <summary>
/// Naming used by every later lab: plural noun + version (<c>orders.v1</c>). The version changes only when the event
/// cannot stay compatible (Lab 10), or when the number of partitions must grow without breaking the order of a key.
/// </summary>
public static class OrdersTopic
{
    public const string Name = "orders.v1";
    public const int Partitions = 6;
    public static readonly TimeSpan Retention = TimeSpan.FromDays(30);

    /// <summary>Creates the topic. Safe to call twice; an existing topic is left as it is.</summary>
    public static async Task<bool> CreateAsync(
        IAdminClient admin, string name = Name, int partitions = Partitions, short replicas = 3, int minInSync = 2)
    {
        var topic = new TopicSpecification
        {
            Name = name,
            NumPartitions = partitions,
            ReplicationFactor = replicas,
            Configs = new()
            {
                ["min.insync.replicas"] = minInSync.ToString(CultureInfo.InvariantCulture),
                ["retention.ms"] = ((long)Retention.TotalMilliseconds).ToString(CultureInfo.InvariantCulture),
                ["cleanup.policy"] = "delete",
            },
        };
        try
        {
            await admin.CreateTopicsAsync([topic]);
            await UntilVisibleAsync(admin, name, partitions);
            return true;
        }
        catch (CreateTopicsException e) when (e.Results.All(r => r.Error.Code == ErrorCode.TopicAlreadyExists)) { return false; }
    }

    /// <summary>The controller makes the change; the brokers, and so the clients, hear about it a moment later.</summary>
    public static async Task UntilVisibleAsync(IAdminClient admin, string name, int partitions)
    {
        while (admin.GetMetadata(name, TimeSpan.FromSeconds(10)).Topics[0].Partitions.Count(p => p.Leader >= 0) != partitions)
            await Task.Delay(50);
    }
}
