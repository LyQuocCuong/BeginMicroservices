using ShopFlow.ServiceDefaults;
using Yarp.ReverseProxy.Transforms;

namespace ShopFlow.Gateway;

/// <param name="Id">Never the raw key: this value ends up in logs, Redis keys and headers.</param>
public sealed record Client(string Id, int PermitLimit);

public sealed class ClientDirectory(IConfiguration configuration, RateLimitSettings limits)
{
    private readonly Dictionary<string, Client> _byKey = configuration.GetSection("Clients").Get<Dictionary<string, Client>>() ?? [];

    /// <returns>null when a key was sent but nobody owns it.</returns>
    public Client? Resolve(string? apiKey, string? address) => string.IsNullOrEmpty(apiKey)
        ? new Client($"ip:{address}", limits.AnonymousPermitLimit)
        : _byKey.GetValueOrDefault(apiKey);
}

public static class ClientIdentity
{
    public const string ApiKeyHeader = "X-Api-Key";
    public const string ClientIdHeader = "X-Client-Id";

    public static Client Client(this HttpContext context) => (Client)context.Items[typeof(Client)]!;

    /// <summary>Works out once who is calling, so that no service behind the gateway needs to know the partner keys.</summary>
    public static void UseClientIdentity(this WebApplication app) => app.Use((context, next) =>
    {
        // A wrong key is refused, not treated as anonymous: the partner should notice a typo now, not under load.
        var directory = context.RequestServices.GetRequiredService<ClientDirectory>();
        if (directory.Resolve(context.Request.Headers[ApiKeyHeader], context.Connection.RemoteIpAddress?.ToString()) is not { } client)
            return Results.Problem("Unknown API key.", statusCode: StatusCodes.Status401Unauthorized).ExecuteAsync(context);

        context.Items[typeof(Client)] = client;
        return next(context);
    });

    /// <summary>Services trust these headers, so whatever the caller put there is replaced. The key itself goes no further.</summary>
    public static ValueTask ForwardAsync(RequestTransformContext context)
    {
        var headers = context.ProxyRequest.Headers;
        headers.Remove(ApiKeyHeader);
        headers.Remove(ClientIdHeader);
        headers.Add(ClientIdHeader, context.HttpContext.Client().Id);
        headers.Remove(RequestBudget.Header);
        headers.Add(RequestBudget.Header, RequestBudget.ToHeader(RequestBudget.Current!.Remaining));
        return ValueTask.CompletedTask;
    }
}
