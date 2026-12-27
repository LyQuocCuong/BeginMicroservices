using System.Collections.Concurrent;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Logging;

namespace ShopFlow.Tests;

/// <summary>One real service in memory, with everything it needs DOWN, unless a setting says otherwise.</summary>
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
            host.UseSetting("ConnectionStrings:kafka", "127.0.0.1:1");
            host.UseSetting("ConnectionStrings:temporal", "127.0.0.1:1");
            host.UseSetting("Logging:LogLevel:Microsoft.Extensions.Diagnostics.HealthChecks", "None");   // "not ready" is what we ask for
            host.UseSetting("Auth:Authority", TestIdentity.Issuer);
            foreach (var (key, value) in settings) host.UseSetting(key, value);
            host.ConfigureTestServices(collection =>
            {
                collection.AddSingleton<ILoggerProvider>(logs);
                if (settings.All(s => s.Key != "Auth:Authority")) TestIdentity.Trust(collection);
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

public static class FakeNetworkExtensions
{
    /// <summary>Stands below every handler of the real clients, where the network would be. Tokens are always to be had.</summary>
    public static void ReplaceNetwork(this IServiceCollection services, HttpMessageHandler network) =>
        services.ConfigureAll<HttpClientFactoryOptions>(options =>
            options.HttpMessageHandlerBuilderActions.Add(handler => handler.PrimaryHandler = new TestIdentity.Endpoint(network)));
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
