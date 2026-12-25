using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

namespace ShopFlow.Bench;

/// <summary>
/// A transport (L4) load balancer: it sees TCP connections and bytes, not calls. Each new CONNECTION goes to the next backend and
/// stays there. It also counts bytes on the wire and can add a round-trip time, because loopback has none.
/// </summary>
public sealed class L4Proxy : IDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly IPEndPoint[] _backends;
    private readonly int[] _connections;
    private readonly ConcurrentBag<Socket> _sockets = [];
    private readonly DelayLine? _delay;
    private long _sent, _received;

    public L4Proxy(IReadOnlyList<IPEndPoint> backends, TimeSpan roundTrip = default)
    {
        _backends = [.. backends];
        _connections = new int[_backends.Length];
        if (roundTrip > TimeSpan.Zero) _delay = new DelayLine(roundTrip / 2);
        _listener.Start();
        _ = AcceptAsync();
    }

    public IPEndPoint EndPoint => (IPEndPoint)_listener.LocalEndpoint;
    public Uri Url => new($"http://{EndPoint}");
    /// <summary>Bytes from the client to the backends, and back.</summary>
    public long Sent => Interlocked.Read(ref _sent);
    public long Received => Interlocked.Read(ref _received);
    /// <summary>Connections opened so far, per backend.</summary>
    public int[] Connections => [.. _connections];

    private async Task AcceptAsync()
    {
        try
        {
            for (var next = 0; ; next = (next + 1) % _backends.Length)
            {
                var client = await _listener.AcceptSocketAsync();
                Interlocked.Increment(ref _connections[next]);
                _ = ServeAsync(client, _backends[next]);
            }
        }
        catch (Exception e) when (e is SocketException or ObjectDisposedException) { }   // disposed
    }

    private async Task ServeAsync(Socket client, IPEndPoint backend)
    {
        var server = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        client.NoDelay = true;
        _sockets.Add(client);
        _sockets.Add(server);
        try { await server.ConnectAsync(backend); }
        catch (SocketException) { client.Dispose(); return; }
        await Task.WhenAny(
            PumpAsync(client, server, read => Interlocked.Add(ref _sent, read)),
            PumpAsync(server, client, read => Interlocked.Add(ref _received, read)));
        client.Dispose();
        server.Dispose();
    }

    private async Task PumpAsync(Socket from, Socket to, Action<int> count)
    {
        var buffer = new byte[64 * 1024];
        try
        {
            while (await from.ReceiveAsync(buffer) is var read and > 0)
            {
                count(read);
                if (_delay is null) await to.SendAsync(buffer.AsMemory(0, read));
                else _delay.Enqueue(buffer.AsSpan(0, read).ToArray(), to);
            }
        }
        catch (Exception e) when (e is SocketException or ObjectDisposedException) { }   // one side hung up
    }

    public void Dispose()
    {
        _listener.Dispose();
        foreach (var socket in _sockets) socket.Dispose();
        _delay?.Dispose();
    }

    /// <summary>Holds every chunk back for a fixed time. One spinning thread: a normal timer on Windows is only exact to ~15 ms.</summary>
    private sealed class DelayLine : IDisposable
    {
        private readonly ConcurrentQueue<(long Due, byte[] Data, Socket To)> _queue = new();
        private readonly long _ticks;
        private volatile bool _stop;

        public DelayLine(TimeSpan delay)
        {
            _ticks = (long)(delay.TotalSeconds * Stopwatch.Frequency);
            new Thread(Run) { IsBackground = true, Name = "delay-line" }.Start();
        }

        public void Enqueue(byte[] data, Socket to) => _queue.Enqueue((Stopwatch.GetTimestamp() + _ticks, data, to));

        private void Run()
        {
            while (!_stop)
            {
                if (!_queue.TryPeek(out var next) || Stopwatch.GetTimestamp() < next.Due) { Thread.SpinWait(20); continue; }
                _queue.TryDequeue(out _);
                try { next.To.Send(next.Data); }
                catch (Exception e) when (e is SocketException or ObjectDisposedException) { }
            }
        }

        public void Dispose() => _stop = true;
    }
}
