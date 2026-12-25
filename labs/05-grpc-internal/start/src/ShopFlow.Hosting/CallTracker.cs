using Grpc.Core;
using Grpc.Core.Interceptors;

namespace ShopFlow.Hosting;

/// <summary>Counts the gRPC calls of ONE service instance: how many came in, how many are still running.</summary>
public sealed class CallTracker : Interceptor
{
    private int _active, _total;

    public int Active => Volatile.Read(ref _active);
    public int Total => Volatile.Read(ref _total);

    public override async Task<TResponse> UnaryServerHandler<TRequest, TResponse>(
        TRequest request, ServerCallContext context, UnaryServerMethod<TRequest, TResponse> continuation)
    {
        Enter();
        try { return await continuation(request, context); }
        finally { Interlocked.Decrement(ref _active); }
    }

    public override async Task ServerStreamingServerHandler<TRequest, TResponse>(
        TRequest request, IServerStreamWriter<TResponse> responseStream, ServerCallContext context,
        ServerStreamingServerMethod<TRequest, TResponse> continuation)
    {
        Enter();
        try { await continuation(request, responseStream, context); }
        finally { Interlocked.Decrement(ref _active); }
    }

    private void Enter()
    {
        Interlocked.Increment(ref _total);
        Interlocked.Increment(ref _active);
    }
}
