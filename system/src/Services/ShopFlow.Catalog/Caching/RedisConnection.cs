using StackExchange.Redis;

namespace ShopFlow.Catalog.Caching;

/// <summary>One connection per process, made in the background: neither the start nor a request ever waits for a Redis that is away.</summary>
public sealed class RedisConnection(string connectionString) : IAsyncDisposable
{
    private readonly Lazy<Task<IConnectionMultiplexer>> _connection = new(async () => await ConnectionMultiplexer.ConnectAsync(Options(connectionString)));

    public Task<IConnectionMultiplexer> GetAsync() => _connection.Value;

    private static ConfigurationOptions Options(string connectionString)
    {
        var options = ConfigurationOptions.Parse(connectionString);
        options.AbortOnConnectFail = false;              // start without Redis, connect when it is back
        options.BacklogPolicy = BacklogPolicy.FailFast;  // no connection: say so now, the default waits up to 5 seconds
        return options;
    }

    public async ValueTask DisposeAsync()
    {
        // Still connecting: do not make the shutdown wait for a Redis that is away.
        if (_connection is { IsValueCreated: true, Value.IsCompletedSuccessfully: true }) await (await _connection.Value).DisposeAsync();
    }
}
