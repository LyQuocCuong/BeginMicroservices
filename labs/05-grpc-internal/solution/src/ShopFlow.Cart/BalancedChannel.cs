using System.Net;
using Grpc.Core;
using Grpc.Net.Client;
using Grpc.Net.Client.Balancer;
using Grpc.Net.Client.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ShopFlow.Cart;

/// <summary>Client-side load balancing: the channel knows every replica, keeps a connection to each, and picks one per CALL.</summary>
public static class BalancedChannel
{
    public static GrpcChannel Create(IReadOnlyList<IPEndPoint> replicas)
    {
        // The resolver answers "who is there?". On Kubernetes: "dns:///catalog-headless:8080" with a DnsResolverFactory(refreshInterval).
        var services = new ServiceCollection()
            .AddSingleton<ResolverFactory>(new StaticResolverFactory(_ => replicas.Select(r => new BalancerAddress(r.Address.ToString(), r.Port))))
            .BuildServiceProvider();

        return GrpcChannel.ForAddress("static:///catalog", new GrpcChannelOptions
        {
            // The scheme now names the resolver instead of http/https, so TLS yes/no must be said here.
            Credentials = ChannelCredentials.Insecure,
            ServiceProvider = services,
            // The balancer answers "who takes this call?". Without this line it is pick_first: one replica gets everything.
            ServiceConfig = new ServiceConfig { LoadBalancingConfigs = { new RoundRobinConfig() } },
        });
    }
}
