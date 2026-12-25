using System.Net;
using Grpc.Net.Client;

namespace ShopFlow.Cart;

/// <summary>Client-side load balancing: the channel knows every replica, keeps a connection to each, and picks one per CALL.</summary>
public static class BalancedChannel
{
    // TODO Lab 05 (6): a channel that knows ALL replicas and picks one per call.
    //   - a resolver that returns the given addresses (StaticResolverFactory, registered in a ServiceCollection) and a "static:///..." address
    //   - a ServiceConfig that chooses round_robin; the default is pick_first
    //   - the address no longer says http or https, so the channel needs Credentials
    public static GrpcChannel Create(IReadOnlyList<IPEndPoint> replicas)
    {
        return GrpcChannel.ForAddress($"http://{replicas[0]}");   // naive: the first one takes everything
    }
}
