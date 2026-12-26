using System.Net;
using System.Net.Sockets;
using System.Threading.Channels;

namespace ShopFlow.Load;

/// <summary>Stands between the Catalog and Redis and makes the network slow or cuts it: Redis itself is healthy the whole time.</summary>
public sealed class SlowProxy : IAsyncDisposable
{
    private readonly TcpListener _listener;
    private readonly (string Host, int Port) _target;
    private readonly CancellationTokenSource _stop = new();
    private readonly List<TcpClient> _clients = [];
    private volatile bool _cut;
    private long _delayTicks;

    public SlowProxy(int port, string target)
    {
        var parts = target.Split(':');
        _target = (parts[0], int.Parse(parts[1]));
        _listener = new TcpListener(IPAddress.Loopback, port);
        _listener.Start();
        _ = AcceptAsync();
    }

    public string Address => $"127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}";

    /// <summary>Added to every answer. The order of the answers stays the same, and several can be on their way at once.</summary>
    public TimeSpan Delay { get => new(Interlocked.Read(ref _delayTicks)); set => Interlocked.Exchange(ref _delayTicks, value.Ticks); }

    /// <summary>Closes every connection and refuses new ones, like a dead server.</summary>
    public void Cut()
    {
        _cut = true;
        lock (_clients) { foreach (var client in _clients) client.Dispose(); _clients.Clear(); }
    }

    public void Restore() => _cut = false;

    private async Task AcceptAsync()
    {
        try
        {
            while (true)
            {
                var client = await _listener.AcceptTcpClientAsync(_stop.Token);
                if (_cut) { client.Dispose(); continue; }
                _ = ServeAsync(client);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or SocketException or ObjectDisposedException) { }
    }

    private async Task ServeAsync(TcpClient client)
    {
        using var server = new TcpClient();
        lock (_clients) { _clients.Add(client); _clients.Add(server); }
        try
        {
            await server.ConnectAsync(_target.Host, _target.Port, _stop.Token);
            client.NoDelay = server.NoDelay = true;
            await Task.WhenAny(client.GetStream().CopyToAsync(server.GetStream(), _stop.Token), CopySlowlyAsync(server.GetStream(), client.GetStream()));
        }
        catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException or OperationCanceledException) { }
        finally { client.Dispose(); }
    }

    private async Task CopySlowlyAsync(NetworkStream from, NetworkStream to)
    {
        var queue = Channel.CreateUnbounded<(long Due, byte[] Bytes)>();
        var writer = Task.Run(async () =>
        {
            await foreach (var (due, bytes) in queue.Reader.ReadAllAsync(_stop.Token))
            {
                var wait = due - Environment.TickCount64;
                if (wait > 0) await Task.Delay((int)wait, _stop.Token);
                await to.WriteAsync(bytes, _stop.Token);
            }
        });
        var buffer = new byte[64 * 1024];
        for (int read; (read = await from.ReadAsync(buffer, _stop.Token)) > 0;)
            queue.Writer.TryWrite((Environment.TickCount64 + (long)Delay.TotalMilliseconds, buffer[..read]));
        queue.Writer.Complete();
        await writer;
    }

    public ValueTask DisposeAsync()
    {
        _stop.Cancel();
        Cut();
        _listener.Dispose();
        return default;
    }
}
