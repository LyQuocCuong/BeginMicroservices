using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace ShopFlow.Hosting;

/// <summary>
/// A service instance with two ports. Without TLS there is no ALPN, so one port cannot offer HTTP/1.1 and HTTP/2 at the same time:
/// REST (HTTP/1.1) and gRPC (HTTP/2 cleartext, "h2c") each get their own. Port 0 = any free port.
/// </summary>
public sealed class ServiceHost : IAsyncDisposable
{
    private readonly WebApplication _app;

    private ServiceHost(WebApplication app, IPEndPoint rest, IPEndPoint grpc) => (_app, Rest, Grpc) = (app, rest, grpc);

    public IPEndPoint Rest { get; }
    public IPEndPoint Grpc { get; }
    public Uri RestUrl => new($"http://{Rest}");
    public Uri GrpcUrl => new($"http://{Grpc}");
    public CallTracker Calls => Get<CallTracker>();

    public T Get<T>() where T : notnull => _app.Services.GetRequiredService<T>();

    public static async Task<ServiceHost> StartAsync(
        Action<IServiceCollection> services, Action<WebApplication> map, int restPort = 0, int grpcPort = 0)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        // A handler that fails because its caller gave up is normal in this lab, not a page of stack traces.
        builder.Logging.AddFilter("Grpc", LogLevel.None);

        ListenOptions? rest = null, grpc = null;
        builder.WebHost.ConfigureKestrel(kestrel =>
        {
            kestrel.Listen(IPAddress.Loopback, restPort, o => { o.Protocols = HttpProtocols.Http1; rest = o; });
            kestrel.Listen(IPAddress.Loopback, grpcPort, o => { o.Protocols = HttpProtocols.Http2; grpc = o; });
        });

        builder.Services.AddSingleton<CallTracker>();
        builder.Services.AddGrpc(o => o.Interceptors.Add<CallTracker>());
        services(builder.Services);

        var app = builder.Build();
        map(app);
        await app.StartAsync();
        return new ServiceHost(app, rest!.IPEndPoint!, grpc!.IPEndPoint!);
    }

    public Task WaitForShutdownAsync() => _app.WaitForShutdownAsync();

    public async ValueTask DisposeAsync()
    {
        // Do not wait 30 seconds for calls that hang on purpose.
        using var hurry = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));
        try { await _app.StopAsync(hurry.Token); } catch (OperationCanceledException) { }
        await _app.DisposeAsync();
    }
}
