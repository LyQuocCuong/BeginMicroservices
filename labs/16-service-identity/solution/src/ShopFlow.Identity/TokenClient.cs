using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;

namespace ShopFlow.Identity;

/// <summary>
/// Gets the token for the next call. Two questions, two methods, and the caller has to choose: a service that works for a user must
/// not fall back to its own rights without anybody noticing (the confused deputy).
/// </summary>
public sealed class TokenClient(HttpClient http, AuthOptions auth, TokenCache cache)
{
    /// <summary>Nobody has asked us: a job at night. Client credentials: the token is about this service, there is no user in it.</summary>
    public Task<string> AsMyselfAsync(string scope, CancellationToken ct) =>
        cache.GetAsync($"self {scope}", () => AskAsync(ct, ("grant_type", "client_credentials"), ("scope", scope)), ct);

    /// <summary>
    /// A user has asked us. Token exchange (RFC 8693): the new token is still about the user, but it was issued to us, it opens
    /// only <paramref name="audience"/>, and only for <paramref name="scope"/>.
    /// </summary>
    public Task<string> OnBehalfOfAsync(string userToken, string audience, string scope, CancellationToken ct) =>
        cache.GetAsync($"{Fingerprint(userToken)} {audience} {scope}", () => AskAsync(ct,
            ("grant_type", "urn:ietf:params:oauth:grant-type:token-exchange"),
            ("subject_token", userToken),
            ("subject_token_type", "urn:ietf:params:oauth:token-type:access_token"),
            ("audience", audience),
            ("scope", scope)), ct);

    private async Task<IssuedToken> AskAsync(CancellationToken ct, params (string Name, string Value)[] fields)
    {
        using var form = new FormUrlEncodedContent(fields.Select(f => KeyValuePair.Create(f.Name, f.Value)));
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{auth.Authority}/protocol/openid-connect/token") { Content = form };
        request.Headers.Authorization = new("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(
            $"{Uri.EscapeDataString(auth.ClientId!)}:{Uri.EscapeDataString(auth.ClientSecret!)}")));
        try
        {
            using var response = await http.SendAsync(request, ct);
            if (response.IsSuccessStatusCode) return (await response.Content.ReadFromJsonAsync<IssuedToken>(ct))!;
            if ((int)response.StatusCode >= 500) throw new IdentityProviderAwayException();
            var refusal = await response.Content.ReadFromJsonAsync<Refusal>(ct);
            throw new TokenRefusedException(refusal!.Error, refusal.Description);
        }
        catch (Exception e) when (e is HttpRequestException || (e is TaskCanceledException && !ct.IsCancellationRequested))
        {
            throw new IdentityProviderAwayException(e);
        }
    }

    /// <summary>The key of the cache. Not the token itself: keys end up in dumps and metrics.</summary>
    private static string Fingerprint(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private sealed record Refusal([property: JsonPropertyName("error")] string Error, [property: JsonPropertyName("error_description")] string? Description);
}

public sealed record IssuedToken([property: JsonPropertyName("access_token")] string Value, [property: JsonPropertyName("expires_in")] int ExpiresIn);

/// <summary>Without it every call to Payment costs one more call to Keycloak, and Keycloak becomes the busiest service of all.</summary>
public sealed class TokenCache : IDisposable
{
    /// <summary>A token that expires on its way is refused. So we stop using it a little earlier.</summary>
    public static readonly TimeSpan Margin = TimeSpan.FromSeconds(30);

    private readonly MemoryCache _tokens = new(new MemoryCacheOptions { SizeLimit = 10_000 });
    private readonly SemaphoreSlim[] _gates = [.. Enumerable.Range(0, 64).Select(_ => new SemaphoreSlim(1))];

    public async Task<string> GetAsync(string key, Func<Task<IssuedToken>> ask, CancellationToken ct)
    {
        if (_tokens.TryGetValue(key, out string? known)) return known!;

        // One at a time per key: when a token expires, a hundred requests must not all ask for the next one.
        var gate = _gates[(uint)key.GetHashCode() % _gates.Length];
        await gate.WaitAsync(ct);
        try
        {
            if (_tokens.TryGetValue(key, out known)) return known!;
            var token = await ask();   // an exception is not remembered: the next request asks again
            var useful = TimeSpan.FromSeconds(token.ExpiresIn) - Margin;
            if (useful > TimeSpan.Zero) _tokens.Set(key, token.Value, new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = useful, Size = 1 });
            return token.Value;
        }
        finally { gate.Release(); }
    }

    public void Dispose() => _tokens.Dispose();
}

public static class TokenClientRegistration
{
    /// <summary>For a service that calls other services.</summary>
    public static void AddTokenClient(this IServiceCollection services)
    {
        services.AddSingleton<TokenCache>();
        services.AddHttpClient<TokenClient>(http => http.Timeout = TimeSpan.FromSeconds(3));
    }
}
