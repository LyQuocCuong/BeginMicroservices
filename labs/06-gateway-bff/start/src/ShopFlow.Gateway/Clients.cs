using Yarp.ReverseProxy.Transforms;

namespace ShopFlow.Gateway;

/// <param name="Id">Never the raw key: this value ends up in logs, Redis keys and headers.</param>
public sealed record Client(string Id, int PermitLimit);

public sealed class ClientDirectory(IConfiguration configuration)
{
    private readonly Dictionary<string, Client> _byKey =
        configuration.GetSection("Clients").Get<Dictionary<string, Client>>() ?? [];
    private readonly int _anonymousLimit = configuration.GetValue("RateLimiting:AnonymousPermitLimit", 20);

    /// <returns>null when a key was sent but nobody owns it.</returns>
    public Client? Resolve(string? apiKey, string? address)
    {
        // TODO Lab 06 (2): today everybody is anonymous. No key: a client per IP address, as here. A known key: the client
        // that owns it. A key nobody owns: null, which the middleware below turns into a 401.
        return new Client($"ip:{address}", _anonymousLimit);
    }
}

/// <summary>Works out once who is calling, so that no service behind the gateway needs to know the partner keys.</summary>
public sealed class ClientIdentityMiddleware(RequestDelegate next, ClientDirectory directory)
{
    public Task InvokeAsync(HttpContext context)
    {
        // A wrong key is refused, not treated as anonymous: the partner should notice a typo now, not under load.
        if (directory.Resolve(context.Request.Headers[ClientHeaders.ApiKey], context.Connection.RemoteIpAddress?.ToString()) is not { } client)
            return Results.Problem("Unknown API key.", statusCode: StatusCodes.Status401Unauthorized).ExecuteAsync(context);

        context.Items[typeof(Client)] = client;
        return next(context);
    }
}

public static class ClientHeaders
{
    public const string ApiKey = "X-Api-Key";
    public const string ClientId = "X-Client-Id";

    public static Client Client(this HttpContext context) => (Client)context.Items[typeof(Client)]!;

    /// <summary>Services trust X-Client-Id, so whatever the caller put there is replaced. The key itself goes no further.</summary>
    public static ValueTask ForwardAsync(RequestTransformContext context)
    {
        // TODO Lab 06 (2): YARP has already copied all headers of the caller to context.ProxyRequest. Remove what the services
        // must not see or must not trust, then add the id of the client the gateway itself identified.
        return ValueTask.CompletedTask;
    }
}
