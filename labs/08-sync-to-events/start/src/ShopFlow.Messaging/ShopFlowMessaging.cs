using System.Text.Json;
using JasperFx.CodeGeneration;
using JasperFx.CodeGeneration.Model;
using Npgsql;
using Wolverine;
using Wolverine.ErrorHandling;
using Wolverine.Postgresql;
using Wolverine.RabbitMQ;

namespace ShopFlow.Messaging;

/// <summary>What every ShopFlow service shares: outbox + inbox in its own database, RabbitMQ, CloudEvents on the wire.</summary>
public static class ShopFlowMessaging
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static WolverineOptions UseShopFlowMessaging(this WolverineOptions opts, string service, NpgsqlDataSource db, ServiceSettings settings)
    {
        opts.ServiceName = service;                                  // becomes the CloudEvents "source"
        opts.Discovery.DisableConventionalDiscovery();               // each service names its handlers
        opts.CodeGeneration.TypeLoadMode = TypeLoadMode.Dynamic;     // production: generate at build time, TypeLoadMode.Static
        opts.ServiceLocationPolicy = ServiceLocationPolicy.AlwaysAllowed;
        opts.Durability.Mode = DurabilityMode.Solo;                  // one instance per service in this lab

        opts.PersistMessagesWithPostgresql(db, "wolverine");
        opts.Policies.UseDurableOutboxOnAllSendingEndpoints();
        opts.Policies.UseDurableInboxOnAllListeners();
        opts.UseRabbitMq(new Uri(settings.Rabbit)).AutoProvision().DisableSystemRequestReplyQueueDeclaration();

        // A few retries, then the dead-letter queue: never lost, never retried forever.
        opts.Policies.OnAnyException().RetryWithCooldown(
            TimeSpan.FromMilliseconds(100), TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(1));
        return opts;
    }

    /// <summary>Publishes <typeparamref name="T"/> to a topic exchange. The publisher never learns which queues are bound to it.</summary>
    public static WolverineOptions PublishEvent<T>(this WolverineOptions opts, string exchange, string routingKey)
    {
        opts.PublishMessage<T>()
            .ToRabbitRoutingKey(exchange, routingKey, e => e.ExchangeType = ExchangeType.Topic)
            .InteropWithCloudEvents(Json);
        return opts;
    }

    /// <summary>The subscriber owns the queue and the binding. One queue per service: each service gets its own copy.</summary>
    public static RabbitMqListenerConfiguration SubscribeTo(this WolverineOptions opts, string exchange, string queue, params string[] routingKeys)
    {
        opts.ConfigureRabbitMq().DeclareExchange(exchange, e => e.ExchangeType = ExchangeType.Topic);
        return opts.ListenToRabbitQueue(queue, q => { foreach (var key in routingKeys) q.BindExchange(exchange, key); })
            .InteropWithCloudEvents(Json);
    }
}
