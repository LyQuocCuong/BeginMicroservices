using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace ShopFlow.Messaging;

/// <summary>One durable queue per kind of message. Small on purpose: Lab 08 shows what a real messaging library adds.</summary>
/// <param name="prefix">Goes in front of every queue name. Empty in production; a test uses its own and shares the broker with others.</param>
public sealed class Bus(string address, string prefix = "") : IAsyncDisposable
{
    private readonly SemaphoreSlim one = new(1, 1);
    private IConnection? connection;
    private IChannel? sender;

    /// <summary>Returns when the broker has the message on its side.</summary>
    public async Task SendAsync(string queue, string json, CancellationToken ct = default)
    {
        await one.WaitAsync(ct);
        try
        {
            if (sender is not { IsOpen: true }) sender = await OpenAsync(ct);
            await DeclareAsync(sender, queue, ct);
            await sender.BasicPublishAsync("", prefix + queue, mandatory: true, new BasicProperties { Persistent = true }, System.Text.Encoding.UTF8.GetBytes(json), ct);
        }
        finally { one.Release(); }
    }

    public Task SendAsync<T>(string queue, T message, CancellationToken ct = default) => SendAsync(queue, JsonSerializer.Serialize(message, JsonSerializerOptions.Web), ct);

    /// <summary>One message after the other. A message is gone when the handler is done; after an error it comes once more.</summary>
    public async Task<IAsyncDisposable> ListenAsync<T>(string queue, Func<T, CancellationToken, Task> handle, CancellationToken ct = default)
    {
        await one.WaitAsync(ct);
        IChannel channel;
        try { channel = await OpenAsync(ct); } finally { one.Release(); }
        await DeclareAsync(channel, queue, ct);
        await channel.BasicQosAsync(0, 1, false, ct);
        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.ReceivedAsync += async (_, message) =>
        {
            try
            {
                await handle(JsonSerializer.Deserialize<T>(message.Body.Span, JsonSerializerOptions.Web)!, message.CancellationToken);
                await channel.BasicAckAsync(message.DeliveryTag, false, message.CancellationToken);
            }
            catch (Exception) when (!message.CancellationToken.IsCancellationRequested) { await channel.BasicNackAsync(message.DeliveryTag, false, requeue: !message.Redelivered); }
        };
        await channel.BasicConsumeAsync(prefix + queue, autoAck: false, consumer, ct);
        return channel;
    }

    private async Task<IChannel> OpenAsync(CancellationToken ct)
    {
        connection ??= await new ConnectionFactory { Uri = new Uri(address) }.CreateConnectionAsync(ct);
        return await connection.CreateChannelAsync(new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true), ct);
    }

    private Task DeclareAsync(IChannel channel, string queue, CancellationToken ct) =>
        channel.QueueDeclareAsync(prefix + queue, durable: true, exclusive: false, autoDelete: false, cancellationToken: ct);

    public async ValueTask DisposeAsync() { if (connection is not null) await connection.DisposeAsync(); }
}

/// <summary>Reads a queue as long as the service runs, and waits for a broker that is not there yet.</summary>
public abstract class Listener<T>(Bus bus, string queue, ILogger log) : BackgroundService
{
    protected abstract Task HandleAsync(T message, CancellationToken ct);

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
            try
            {
                await using var listening = await bus.ListenAsync<T>(queue, HandleAsync, stop);
                await Task.Delay(Timeout.Infinite, stop);
            }
            catch (Exception ex) when (!stop.IsCancellationRequested) { log.LogWarning("No broker yet: {Reason}", ex.Message); await Task.Delay(500, stop); }
    }
}

public static class MessagingSetup
{
    public static IServiceCollection AddBus(this IServiceCollection services, IConfiguration configuration) =>
        services.AddSingleton(new Bus(configuration.GetConnectionString("rabbitmq") ?? throw new InvalidOperationException("ConnectionStrings:rabbitmq is missing"), configuration["Messaging:Prefix"] ?? ""));
}
