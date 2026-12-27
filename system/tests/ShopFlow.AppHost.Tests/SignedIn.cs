using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace ShopFlow.AppHost.Tests;

/// <param name="Program">The client in Keycloak: shop-web, back-office, or a service that works on its own account.</param>
/// <param name="User">Null: the program itself.</param>
public sealed record Caller(string Program, string? Scope, string? User)
{
    public static Caller Customer(string user) => new("shop-web", null, user);
    public static Caller Staff(string user, string scope) => new("back-office", scope, user);
    public static Caller Service(string name, string scope) => new(name, scope, null);
}

/// <summary>Real tokens from the real Keycloak, renewed before they expire: the tests together take longer than a token lives.</summary>
public sealed class SignedIn(Uri keycloak, Caller caller) : DelegatingHandler(new SocketsHttpHandler())
{
    private static readonly HttpClient Http = new();
    private static readonly ConcurrentDictionary<Caller, (string Token, DateTime Until)> Tokens = new();

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        request.Headers.Authorization = new("Bearer", await TokenAsync(ct));
        return await base.SendAsync(request, ct);
    }

    private async Task<string> TokenAsync(CancellationToken ct)
    {
        if (Tokens.TryGetValue(caller, out var known) && known.Until > DateTime.UtcNow) return known.Token;
        List<KeyValuePair<string, string>> form = caller.User is { } user
            ? [new("grant_type", "password"), new("username", user), new("password", "demo")]
            : [new("grant_type", "client_credentials")];
        if (caller.Scope is { } scope) form.Add(new("scope", scope));
        using var ask = new HttpRequestMessage(HttpMethod.Post, new Uri(keycloak, "/realms/shopflow/protocol/openid-connect/token")) { Content = new FormUrlEncodedContent(form) };
        ask.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{caller.Program}:{caller.Program}-dev-secret")));
        using var answer = await Http.SendAsync(ask, ct);
        answer.EnsureSuccessStatusCode();
        var token = (await answer.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("access_token").GetString()!;
        Tokens[caller] = (token, DateTime.UtcNow.AddMinutes(4));
        return token;
    }
}
