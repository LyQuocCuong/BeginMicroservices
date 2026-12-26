using Aspire.Hosting.Dotnet;

// dotnet run --project src/ShopFlow.AppHost   → the whole of ShopFlow, plus the dashboard.
var builder = DistributedApplication.CreateBuilder(args);

// One server on a laptop, one DATABASE per service: nobody has a connection string to somebody else's tables (Lab 02).
var postgres = builder.AddPostgres("postgres").WithImageTag("17-alpine").WithArgs("-c", "max_connections=300");
var rabbitmq = builder.AddRabbitMQ("rabbitmq").WithImageTag("4.4").WithManagementPlugin();
// Counters and cached pages: both can be thrown away, so nothing is written to disk and the memory has a limit.
var redis = builder.AddRedis("redis").WithImageTag("8.8.6-alpine")
    .WithArgs("--save", "", "--appendonly", "no", "--maxmemory", "128mb", "--maxmemory-policy", "allkeys-lfu");
var mongo = builder.AddMongoDB("mongo").WithImageTag("8.0.40").WithArgs("--wiredTigerCacheSizeGB", "0.25");
var kafka = AddKafka();
// The state of all waiting orders is in here, in memory: enough for a laptop. Production: temporalio/server + PostgreSQL (Lab 15).
var temporal = builder.AddContainer("temporal", "temporalio/temporal", "1.11.0")
    .WithArgs("server", "start-dev", "--ip", "0.0.0.0", "--log-level", "warn")
    .WithEndpoint(targetPort: 7233, name: "client", scheme: "tcp").WithHttpEndpoint(targetPort: 8233, name: "ui")
    .WithContainerRuntimeArgs("--memory", "500m");
var kafkaAddress = ReferenceExpression.Create($"{kafka.GetEndpoint("client").Property(EndpointProperty.HostAndPort)}");

// WithReference between services is service discovery only. No WaitFor on a neighbour or on RabbitMQ: in production nobody
// starts things in a nice order either, and every service copes with that by itself.
var catalog = WithDatabase(AddService("catalog", "ShopFlow.Catalog")).WithReference(redis);
var inventory = WithDatabase(AddService("inventory", "ShopFlow.Inventory")).WithReference(rabbitmq);
var ordering = WithDatabase(AddService("ordering", "ShopFlow.Ordering")).WithReference(rabbitmq)
    .WithEnvironment("ConnectionStrings__kafka", kafkaAddress)
    .WithReference(catalog)
    .WithReference(inventory);

var payment = WithDatabase(AddService("payment", "ShopFlow.Payment")).WithReference(rabbitmq);
// Orders in instalments. No database, and no WaitFor on Temporal either.
AddService("fulfilment", "ShopFlow.Fulfilment").WithReference(rabbitmq)
    .WithEnvironment("ConnectionStrings__temporal", ReferenceExpression.Create($"{temporal.GetEndpoint("client").Property(EndpointProperty.HostAndPort)}"))
    .WithReference(ordering)
    .WithReference(payment);

// A pure consumer: nobody calls it, so nobody has a reference to it.
WithDatabase(AddService("notification", "ShopFlow.Notification")).WithReference(rabbitmq);

// The read model: it knows the log of Ordering, not Ordering itself.
var historyDatabase = mongo.AddDatabase("order-history-db", databaseName: "order-history");
var history = AddService("order-history", "ShopFlow.OrderHistory")
    .WithReference(historyDatabase, connectionName: "database").WaitFor(historyDatabase)
    .WithEnvironment("ConnectionStrings__kafka", kafkaAddress);

var bff = AddService("web-bff", "ShopFlow.Web.Bff")
    .WithReference(ordering)
    .WithReference(catalog)
    .WithReference(inventory)
    .WithReference(history);
AddService("gateway", "ShopFlow.Gateway")
    .WithReference(redis)
    .WithReference(bff)
    .WithReference(ordering)
    .WithReference(catalog)
    .WithExternalHttpEndpoints();   // the only public entry

builder.Build().Run();

IResourceBuilder<DotnetProjectResource> AddService(string name, string project) =>
    builder.AddDotnetProject(name, $"../Services/{project}/{project}.csproj").WithHttpHealthCheck("/health/ready");

IResourceBuilder<DotnetProjectResource> WithDatabase(IResourceBuilder<DotnetProjectResource> service)
{
    var database = postgres.AddDatabase($"{service.Resource.Name}-db", databaseName: service.Resource.Name);
    return service.WithReference(database, connectionName: "database").WaitFor(database);
}

// One broker is enough for a laptop. Production: three, and replication factor 3 (Lab 09). Aspire.Hosting.Kafka brings another image.
IResourceBuilder<ContainerResource> AddKafka()
{
    var broker = builder.AddContainer("kafka", "apache/kafka", "4.4.0").WithEndpoint(targetPort: 9092, name: "client", scheme: "tcp")
        .WithContainerRuntimeArgs("--memory", "700m");
    // The first contact is only a question: "who are the brokers?". The answer must be the address as seen from the services.
    var client = broker.GetEndpoint("client");
    return broker
        .WithEnvironment("KAFKA_HEAP_OPTS", "-Xms256m -Xmx384m")
        .WithEnvironment("KAFKA_NODE_ID", "1")
        .WithEnvironment("KAFKA_PROCESS_ROLES", "broker,controller")
        .WithEnvironment("KAFKA_CONTROLLER_QUORUM_VOTERS", "1@localhost:9093")
        .WithEnvironment("KAFKA_LISTENERS", "INTERNAL://:19092,CLIENT://:9092,CONTROLLER://:9093")
        .WithEnvironment("KAFKA_ADVERTISED_LISTENERS", () => $"INTERNAL://localhost:19092,CLIENT://localhost:{client.Port}")
        .WithEnvironment("KAFKA_LISTENER_SECURITY_PROTOCOL_MAP", "INTERNAL:PLAINTEXT,CLIENT:PLAINTEXT,CONTROLLER:PLAINTEXT")
        .WithEnvironment("KAFKA_INTER_BROKER_LISTENER_NAME", "INTERNAL")
        .WithEnvironment("KAFKA_CONTROLLER_LISTENER_NAMES", "CONTROLLER")
        .WithEnvironment("KAFKA_AUTO_CREATE_TOPICS_ENABLE", "false")   // a typing error must not become a topic
        .WithEnvironment("KAFKA_OFFSETS_TOPIC_REPLICATION_FACTOR", "1")
        .WithEnvironment("KAFKA_TRANSACTION_STATE_LOG_REPLICATION_FACTOR", "1")
        .WithEnvironment("KAFKA_TRANSACTION_STATE_LOG_MIN_ISR", "1")
        .WithEnvironment("KAFKA_SHARE_COORDINATOR_STATE_TOPIC_REPLICATION_FACTOR", "1")
        .WithEnvironment("KAFKA_SHARE_COORDINATOR_STATE_TOPIC_MIN_ISR", "1")
        // A dead reader is noticed after 10 seconds instead of 45, and a new one gets its partitions sooner.
        .WithEnvironment("KAFKA_GROUP_CONSUMER_MIN_SESSION_TIMEOUT_MS", "10000")
        .WithEnvironment("KAFKA_GROUP_CONSUMER_SESSION_TIMEOUT_MS", "10000")
        .WithEnvironment("KAFKA_GROUP_CONSUMER_MIN_HEARTBEAT_INTERVAL_MS", "2000")
        .WithEnvironment("KAFKA_GROUP_CONSUMER_HEARTBEAT_INTERVAL_MS", "2000");
}

public partial class Program;
