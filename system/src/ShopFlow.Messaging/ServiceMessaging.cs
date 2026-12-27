using System.Text.Json;
using JasperFx.CodeGeneration;
using JasperFx.CodeGeneration.Model;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;
using ShopFlow.ServiceDefaults;
using Wolverine;
using Wolverine.ErrorHandling;
using Wolverine.Postgresql;
using Wolverine.RabbitMQ;

namespace ShopFlow.Messaging;

/// <summary>What every service with events does the same way: outbox + inbox in its OWN database, RabbitMQ, CloudEvents (Lab 08).</summary>
public static class ServiceMessaging
{
    public const string ConnectionName = "rabbitmq";
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <param name="service">Becomes the CloudEvents "source".</param>
    /// <param name="configure">What this service publishes, and which queues it reads with which handlers.</param>
    public static void AddServiceMessaging(this IHostApplicationBuilder builder, string service, Action<WolverineOptions> configure)
    {
        var database = ServiceDatabaseExtensions.DatabaseConnection(builder.Configuration, "messaging");
        builder.AddMessaging(service, database, opts =>
        {
            // Any number of replicas: they share the queue, and what a dead one left in the database a living one takes over.
            opts.Durability.Mode = DurabilityMode.Balanced;
            opts.PersistMessagesWithPostgresql(database, "wolverine");
            opts.Policies.UseDurableOutboxOnAllSendingEndpoints();
            opts.Policies.UseDurableInboxOnAllListeners();
            configure(opts);
        });
        builder.Services.AddSingleton<Outbox>();
    }

    /// <summary>
    /// For a service that only LISTENS and has no database. A message stays in RabbitMQ until its handler has finished, so a crash
    /// repeats it: the handler must be idempotent by itself. No Outbox: such a service cannot publish an event safely.
    /// Never use ScheduleRetry here: without a database the waiting message would be in memory only. Requeue is safe.
    /// </summary>
    public static void AddListenOnlyMessaging(this IHostApplicationBuilder builder, string service, Action<WolverineOptions> configure) =>
        builder.AddMessaging(service, database: null, opts =>
        {
            opts.Durability.Mode = DurabilityMode.Solo;   // nothing to share with other replicas but the queue
            opts.Policies.AllListeners(listener => listener.ProcessInline());
            configure(opts);
        });

    private static void AddMessaging(this IHostApplicationBuilder builder, string service, string? database, Action<WolverineOptions> configure)
    {
        var rabbit = new Uri(Required(builder.Configuration, ConnectionName));

        var before = builder.Services.Count;
        builder.UseWolverine(opts =>
        {
            opts.ServiceName = service;
            opts.Discovery.DisableConventionalDiscovery();               // each service names its handlers
            opts.CodeGeneration.TypeLoadMode = TypeLoadMode.Dynamic;     // production: generate at build time, TypeLoadMode.Static
            opts.ServiceLocationPolicy = ServiceLocationPolicy.AlwaysAllowed;
            opts.Durability.DrainTimeout = TimeSpan.FromSeconds(15);     // on shutdown: finish the running handlers
            opts.UseRabbitMq(rabbit).AutoProvision().DisableSystemRequestReplyQueueDeclaration();

            configure(opts);   // before the general rule below: the first rule that matches wins

            // A few retries, then the dead-letter queue: never lost, never retried forever.
            opts.Policies.OnAnyException().RetryWithCooldown(
                TimeSpan.FromMilliseconds(100), TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(1));
        });
        builder.Services.StartLater(from: before, database, rabbit);

        builder.Logging.AddFilter("Wolverine", LogLevel.Warning);
        builder.Services.ConfigureOpenTelemetryTracerProvider(tracing => tracing.AddSource("Wolverine"));
        builder.Services.ConfigureOpenTelemetryMeterProvider(metrics => metrics.AddMeter($"Wolverine:{service}"));
    }

    /// <summary>To a topic exchange. The publisher never learns which queues are bound to it.</summary>
    public static void PublishEvent<T>(this WolverineOptions opts, string exchange, string routingKey) =>
        opts.PublishMessage<T>()
            .ToRabbitRoutingKey(exchange, routingKey, e => e.ExchangeType = ExchangeType.Topic)
            .InteropWithCloudEvents(Json);

    /// <summary>The subscriber owns its queue and the binding. One queue per service: each service gets its own copy.</summary>
    public static void SubscribeTo<THandler>(this WolverineOptions opts, string exchange, string queue, params string[] routingKeys)
    {
        opts.ApplicationAssembly = typeof(THandler).Assembly;
        opts.Discovery.IncludeType<THandler>();
        opts.ConfigureRabbitMq().DeclareExchange(exchange, e => e.ExchangeType = ExchangeType.Topic);
        opts.ListenToRabbitQueue(queue, q => { foreach (var key in routingKeys) q.BindExchange(exchange, key); })
            .InteropWithCloudEvents(Json);
    }

    private static string Required(IConfiguration configuration, string name) => configuration.GetConnectionString(name)
        ?? throw new InvalidOperationException(
            $"ConnectionStrings:{name} is not configured. Start the system with the AppHost, or set ConnectionStrings__{name}.");
}
