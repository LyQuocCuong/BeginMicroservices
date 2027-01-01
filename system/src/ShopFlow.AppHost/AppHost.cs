using System.Net;
using System.Net.Sockets;
using Aspire.Hosting.Dotnet;
using Microsoft.Extensions.Configuration;

// dotnet run --project src/ShopFlow.AppHost   → the whole of ShopFlow, plus the dashboard.
var builder = DistributedApplication.CreateBuilder(args);

// One server on a laptop, one DATABASE per service: nobody has a connection string to somebody else's tables (Lab 02).
// The scripts create the databases, and an account for each that gets into no other one (Lab 28).
var postgres = builder.AddPostgres("postgres").WithImageTag("17-alpine").WithArgs("-c", "max_connections=300")
    .WithBindMount("../../database", "/docker-entrypoint-initdb.d", isReadOnly: true);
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
// Who people and services are (Lab 16). The issuer in a token is the address that was asked, so everybody uses this one: "localhost" and
// "127.0.0.1" are two different issuers. start-dev: plain HTTP, and its database dies with the container.
var keycloak = builder.AddContainer("keycloak", "quay.io/keycloak/keycloak", "26.8.4").WithArgs("start-dev", "--import-realm")
    .WithEnvironment("KC_BOOTSTRAP_ADMIN_USERNAME", "admin").WithEnvironment("KC_BOOTSTRAP_ADMIN_PASSWORD", "admin")
    .WithBindMount("../../keycloak", "/opt/keycloak/data/import", isReadOnly: true)
    .WithHttpEndpoint(port: 5507, targetPort: 8080).WithHttpHealthCheck("/realms/shopflow")
    .WithContainerRuntimeArgs("--memory", "1g");
// What WE need to see it work (Lab 20). The shop never waits for it. Observability=false: about 800 MB less, and the telemetry goes to
// the dashboard of Aspire instead.
var collector = builder.Configuration.GetValue("Observability", true) ? AddObservability() : null;
var kafkaAddress = ReferenceExpression.Create($"127.0.0.1:{kafka.GetEndpoint("client").Property(EndpointProperty.Port)}");

// WithReference between services is service discovery only. No WaitFor on a neighbour, RabbitMQ or Keycloak: in production nobody
// starts things in a nice order either, and every service copes with that by itself.
var catalog = WithDatabase(AddService("catalog", "ShopFlow.Catalog")).WithReference(redis);
var inventory = WithDatabase(AddService("inventory", "ShopFlow.Inventory")).WithReference(rabbitmq);
var ordering = WithDatabase(AddService("ordering", "ShopFlow.Ordering")).WithReference(rabbitmq)
    .WithEnvironment("ConnectionStrings__kafka", kafkaAddress)
    .WithReference(catalog)
    .WithReference(inventory);

var payment = WithDatabase(AddService("payment", "ShopFlow.Payment")).WithReference(rabbitmq);
// Orders in instalments. No database, and no WaitFor on Temporal either.
var fulfilment = AddService("fulfilment", "ShopFlow.Fulfilment").WithReference(rabbitmq)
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
    .WithReference(fulfilment)
    .WithExternalHttpEndpoints();   // the only public entry, together with the sign-in at Keycloak

builder.Build().Run();

IResourceBuilder<DotnetProjectResource> AddService(string name, string project)
{
    var service = builder.AddDotnetProject(name, $"../Services/{project}/{project}.csproj").WithHttpHealthCheck("/health/ready")
        .WithEnvironment("Auth__Authority", ReferenceExpression.Create($"{keycloak.GetEndpoint("http")}/realms/shopflow"));
    return collector is null ? service : service
        .WithEnvironment("OTEL_EXPORTER_OTLP_ENDPOINT", collector.GetEndpoint("otlp"))
        .WithEnvironment("OTEL_METRIC_EXPORT_INTERVAL", "5000");   // Aspire asks for every second: nine services, and nobody looks that often
}

// One address for the services, five stores and pages behind it. None of them keeps anything: a month of history needs volumes, and in
// production other people's machines.
IResourceBuilder<ContainerResource> AddObservability()
{
    const string Files = "../../observability";
    var tempo = builder.AddContainer("tempo", "grafana/tempo", "3.1.2").WithArgs("-config.file=/etc/tempo.yaml")
        .WithBindMount($"{Files}/tempo.yaml", "/etc/tempo.yaml", isReadOnly: true)
        .WithHttpEndpoint(targetPort: 3200).WithContainerRuntimeArgs("--memory", "700m");
    var loki = builder.AddContainer("loki", "grafana/loki", "3.7.11").WithArgs("-config.file=/etc/loki.yaml")
        .WithBindMount($"{Files}/loki.yaml", "/etc/loki.yaml", isReadOnly: true)
        .WithHttpEndpoint(targetPort: 3100).WithContainerRuntimeArgs("--memory", "500m");
    builder.AddContainer("alertmanager", "prom/alertmanager", "v0.35.1").WithArgs("--config.file=/etc/alertmanager.yaml")
        .WithBindMount($"{Files}/alertmanager.yaml", "/etc/alertmanager.yaml", isReadOnly: true)
        .WithHttpEndpoint(port: 5510, targetPort: 9093).WithContainerRuntimeArgs("--memory", "200m");
    // Nobody is scraped: the Collector pushes. The receiver and the exemplars are off by default.
    var prometheus = builder.AddContainer("prometheus", "prom/prometheus", "v3.17.0")
        .WithArgs("--config.file=/etc/prometheus/prometheus.yaml", "--web.enable-otlp-receiver", "--enable-feature=exemplar-storage")
        .WithBindMount($"{Files}/prometheus.yaml", "/etc/prometheus/prometheus.yaml", isReadOnly: true)
        .WithBindMount($"{Files}/rules", "/etc/prometheus/rules", isReadOnly: true)
        .WithHttpEndpoint(port: 5509, targetPort: 9090).WithHttpHealthCheck("/-/ready").WithContainerRuntimeArgs("--memory", "700m");
    builder.AddContainer("grafana", "grafana/grafana", "13.4.1")
        .WithEnvironment("GF_AUTH_ANONYMOUS_ENABLED", "true").WithEnvironment("GF_AUTH_ANONYMOUS_ORG_ROLE", "Admin")   // a laptop only
        .WithEnvironment("GF_AUTH_DISABLE_LOGIN_FORM", "true")
        .WithEnvironment("GF_ANALYTICS_REPORTING_ENABLED", "false").WithEnvironment("GF_ANALYTICS_CHECK_FOR_UPDATES", "false")
        .WithEnvironment("GF_ANALYTICS_CHECK_FOR_PLUGIN_UPDATES", "false").WithEnvironment("GF_NEWS_NEWS_FEED_ENABLED", "false")
        .WithEnvironment("GF_DASHBOARDS_DEFAULT_HOME_DASHBOARD_PATH", "/dashboards/shopflow.json")
        .WithBindMount($"{Files}/grafana/provisioning", "/etc/grafana/provisioning", isReadOnly: true)
        .WithBindMount($"{Files}/grafana/dashboards", "/dashboards", isReadOnly: true)
        .WithHttpEndpoint(port: 5508, targetPort: 3000).WithHttpHealthCheck("/api/health").WithContainerRuntimeArgs("--memory", "700m");
    return builder.AddContainer("collector", "otel/opentelemetry-collector-contrib", "0.167.0").WithArgs("--config=/etc/otelcol/collector.yaml")
        .WithBindMount($"{Files}/collector.yaml", "/etc/otelcol/collector.yaml", isReadOnly: true)
        .WithHttpEndpoint(targetPort: 4317, name: "otlp").WithHttpEndpoint(targetPort: 8888, name: "metrics")
        .WithContainerRuntimeArgs("--memory", "500m")
        .WaitForStart(tempo).WaitForStart(loki).WaitForStart(prometheus);
}

IResourceBuilder<DotnetProjectResource> WithDatabase(IResourceBuilder<DotnetProjectResource> service)
{
    var database = postgres.AddDatabase($"{service.Resource.Name}-db", databaseName: service.Resource.Name);
    // Not WithReference: that would hand out the account of the administrator, which opens the databases of all the others too.
    var name = service.Resource.Name;
    var server = postgres.GetEndpoint("tcp");
    return service.WaitFor(database).WithEnvironment("ConnectionStrings__database", ReferenceExpression.Create(
        $"Host={server.Property(EndpointProperty.Host)};Port={server.Property(EndpointProperty.Port)};Database={name};Username={name}_a;Password={name}-dev-secret"));
}

// One broker is enough for a laptop. Production: three, and replication factor 3 (Lab 09). Aspire.Hosting.Kafka brings another image.
IResourceBuilder<ContainerResource> AddKafka()
{
    // Straight to the container, not through the proxy that Aspire puts in front of every port: after Kafka had been frozen for a minute,
    // that proxy sometimes took new connections and never passed them on, while Kafka itself answered on the port of Docker.
    // Without the proxy we choose the port, and that is needed anyway: the first contact with Kafka is only a question, "who are the
    // brokers?", and the answer must be the address as seen from the services.
    var port = FreePort();
    var broker = builder.AddContainer("kafka", "apache/kafka", "4.4.0")
        .WithEndpoint(port: port, targetPort: 9092, name: "client", scheme: "tcp", isProxied: false)
        .WithContainerRuntimeArgs("--memory", "700m");
    return broker
        .WithEnvironment("KAFKA_HEAP_OPTS", "-Xms256m -Xmx384m")
        .WithEnvironment("KAFKA_NODE_ID", "1")
        .WithEnvironment("KAFKA_PROCESS_ROLES", "broker,controller")
        .WithEnvironment("KAFKA_CONTROLLER_QUORUM_VOTERS", "1@localhost:9093")
        .WithEnvironment("KAFKA_LISTENERS", "INTERNAL://:19092,CLIENT://:9092,CONTROLLER://:9093")
        .WithEnvironment("KAFKA_ADVERTISED_LISTENERS", () => $"INTERNAL://localhost:19092,CLIENT://127.0.0.1:{port}")   // not "localhost": Windows tries ::1 first, where Docker does not listen, and that costs 2 seconds each time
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

// A new port every time: the tests start a second system next to the one you are looking at.
static int FreePort()
{
    using var listener = new TcpListener(IPAddress.Loopback, 0);
    listener.Start();
    return ((IPEndPoint)listener.LocalEndpoint).Port;
}

public partial class Program;
