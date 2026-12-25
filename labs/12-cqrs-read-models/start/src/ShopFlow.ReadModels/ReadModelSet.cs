using Confluent.Kafka;
using Elastic.Clients.Elasticsearch;
using MongoDB.Driver;

namespace ShopFlow.ReadModels;

/// <summary>
/// A generation is one complete build of the read models. Its definition never changes; a new idea is a new generation.
/// v1 is what went live first. v2 finds "nguyen" when the customer is called "Nguyễn".
/// </summary>
public sealed record Generation(string Name, bool FoldAccents)
{
    public static readonly Generation V1 = new("v1", FoldAccents: false);
    public static readonly Generation V2 = new("v2", FoldAccents: true);

    public static Generation Of(string name) => name switch
    {
        "v1" => V1,
        "v2" => V2,
        _ => throw new ArgumentException($"Unknown generation {name}: v1 or v2"),
    };
}

public sealed class ReadModelOptions
{
    public string BootstrapServers { get; set; } = "localhost:21201";
    public string Mongo { get; set; } = "mongodb://localhost:21202";
    public string Elasticsearch { get; set; } = "http://localhost:21203";
    public string Topic { get; set; } = OrdersTopic.Name;
    public string Database { get; set; } = "order_history";
    /// <summary>Support searches this name. The indexes behind it are called alias-v1, alias-v2.</summary>
    public string Alias { get; set; } = "orders";
    /// <summary>The generation this process builds. Which one is SHOWN is decided by <see cref="ReadModelSwitch"/>.</summary>
    public string Generation { get; set; } = "v1";
    /// <summary>True only for Break 1: last arrival wins.</summary>
    public bool IgnoreVersions { get; set; }
}

/// <summary>Hands out the parts of the read models. One instance per process: the clients inside keep connection pools.</summary>
public sealed class ReadModelSet
{
    public ReadModelSet(ReadModelOptions options)
    {
        Options = options;
        Database = new MongoClient(options.Mongo).GetDatabase(options.Database);
        Elastic = new ElasticsearchClient(new ElasticsearchClientSettings(new Uri(options.Elasticsearch)));
        Vault = new PersonalDataVault(Database);
        Switch = new ReadModelSwitch(this);
        Eraser = new PersonalDataEraser(this);
    }

    public ReadModelOptions Options { get; }
    public IMongoDatabase Database { get; }
    public ElasticsearchClient Elastic { get; }
    public PersonalDataVault Vault { get; }
    public ReadModelSwitch Switch { get; }
    public PersonalDataEraser Eraser { get; }

    public OrderHistoryStore Store(string generation) =>
        new(Database, Vault, generation, Options.IgnoreVersions ? OrderProjection.ApplyAsItComes : OrderProjection.Apply);

    public SupportIndex Index(string generation) => new(Elastic, Options.Alias, Generation.Of(generation));

    /// <summary>Every generation has its own consumer group, so it has its own position in the topic and starts at the first event.</summary>
    public string Group(string generation) => $"{Options.Database}.{generation}";

    public IAdminClient KafkaAdmin() => new AdminClientBuilder(new AdminClientConfig { BootstrapServers = Options.BootstrapServers }).Build();

    /// <summary>How many events this generation has not read yet.</summary>
    public async Task<long> LagAsync(IAdminClient admin, string generation) =>
        (await OrdersTopic.LagAsync(admin, Options.BootstrapServers, Group(generation), Options.Topic)).Sum(p => p.Lag);

    public async Task CreateAsync(string generation, CancellationToken ct = default)
    {
        await Store(generation).CreateIndexesAsync(ct);
        await Index(generation).CreateAsync(ct);
        await Switch.GoLiveIfFirstAsync(generation, ct);
    }

    public async Task<IReadOnlyList<string>> GenerationsAsync(CancellationToken ct = default) =>
        [.. (await (await Database.ListCollectionNamesAsync(cancellationToken: ct)).ToListAsync(ct))
            .Where(n => n.StartsWith(OrderHistoryStore.CollectionPrefix, StringComparison.Ordinal)).Select(n => n[OrderHistoryStore.CollectionPrefix.Length..]).Order()];

    /// <summary>Removes a generation that is not live, with its position in the topic. Stop its consumer first.</summary>
    public async Task DropAsync(string generation, CancellationToken ct = default)
    {
        if (await Switch.LiveAsync(ct) == generation) throw new InvalidOperationException($"{generation} is live");
        using var admin = KafkaAdmin();
        try { await admin.DeleteGroupsAsync([Group(generation)]); }
        catch (Confluent.Kafka.Admin.DeleteGroupsException e) when (e.Results.Any(r => r.Error.Code == ErrorCode.NonEmptyGroup))
        {
            throw new InvalidOperationException($"{generation} still has a consumer. Stop it; after a crash Kafka needs 10 more seconds to notice.", e);
        }
        catch (Confluent.Kafka.Admin.DeleteGroupsException e) when (e.Results.All(r => r.Error.Code == ErrorCode.GroupIdNotFound)) { }     // never had one
        await Database.DropCollectionAsync(OrderHistoryStore.CollectionPrefix + generation, ct);
        await Elastic.Indices.DeleteAsync(Index(generation).Name, d => d.IgnoreUnavailable(), ct);
    }
}
