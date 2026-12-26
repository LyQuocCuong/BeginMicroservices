using System.Collections.Concurrent;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
namespace ShopFlow.Platform.Tests;

/// <summary>Every service of the system. A new service gets ONE line here, and the whole standard is checked for it.</summary>
public static class ServiceHosts
{
    public static TheoryData<string> All => ["catalog", "inventory", "ordering", "payment", "notification", "web-bff", "gateway"];
    public static TheoryData<string> WithDatabase => ["catalog", "inventory", "ordering", "payment", "notification"];
    public static TheoryData<string> WithoutDatabase => ["web-bff", "gateway"];

    public static ServiceHost Start(string service, Action<IServiceCollection>? services = null) => service switch
    {
        "catalog" => ServiceHost.For<Catalog.ProductStore>(services),
        "inventory" => ServiceHost.For<Inventory.StockStore>(services),
        "ordering" => ServiceHost.For<Ordering.OrderStore>(services),
        "payment" => ServiceHost.For<Payment.PaymentStore>(services),
        "notification" => ServiceHost.For<Notification.NotificationStore>(services),
        "web-bff" => ServiceHost.For<Web.Bff.OrderPageComposer>(services),
        "gateway" => ServiceHost.For<Gateway.ClientDirectory>(services, ("services:catalog:http:0", "http://127.0.0.1:1")),
        _ => throw new ArgumentOutOfRangeException(nameof(service), service, null),
    };
}

/// <summary>One real service in memory, with its database, RabbitMQ and Redis DOWN: these tests need no Docker.</summary>
public sealed class ServiceHost : IDisposable
{
    private readonly IDisposable _factory;

    public HttpClient Client { get; }
    public IServiceProvider Services { get; }
    public LogRecorder Logs { get; }

    private ServiceHost(IDisposable factory, HttpClient client, IServiceProvider services, LogRecorder logs) =>
        (_factory, Client, Services, Logs) = (factory, client, services, logs);

    public static ServiceHost For<TMarker>(Action<IServiceCollection>? services, params (string Key, string Value)[] settings) where TMarker : class
    {
        var logs = new LogRecorder();
        var factory = new WebApplicationFactory<TMarker>().WithWebHostBuilder(host =>
        {
            // Nobody listens on port 1.
            host.UseSetting("ConnectionStrings:database", "Host=127.0.0.1;Port=1;Username=nobody;Password=none;Timeout=1");
            host.UseSetting("ConnectionStrings:rabbitmq", "amqp://nobody:none@127.0.0.1:1");
            host.UseSetting("ConnectionStrings:redis", "127.0.0.1:1");
            foreach (var (key, value) in settings) host.UseSetting(key, value);
            host.ConfigureTestServices(collection =>
            {
                collection.AddSingleton<ILoggerProvider>(logs);
                services?.Invoke(collection);
            });
        });
        return new ServiceHost(factory, factory.CreateClient(), factory.Services, logs);
    }

    public void Dispose()
    {
        Client.Dispose();
        _factory.Dispose();
    }
}

public sealed record LogEntry(string Category, IReadOnlyDictionary<string, object?> Fields)
{
    public string? Path => Fields.GetValueOrDefault("Path")?.ToString();
}

public sealed class LogRecorder : ILoggerProvider
{
    public ConcurrentQueue<LogEntry> Entries { get; } = new();

    public ILogger CreateLogger(string categoryName) => new Recorder(categoryName, Entries);
    public void Dispose() { }

    private sealed class Recorder(string category, ConcurrentQueue<LogEntry> entries) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            var fields = new Dictionary<string, object?>();
            if (state is IEnumerable<KeyValuePair<string, object?>> pairs)
                foreach (var (key, value) in pairs) fields[key] = value;
            entries.Enqueue(new LogEntry(category, fields));
        }
    }
}
