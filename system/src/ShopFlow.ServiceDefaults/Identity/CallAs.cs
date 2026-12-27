using System.Net.Http.Headers;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;

namespace ShopFlow.ServiceDefaults.Identity;

/// <summary>
/// Whose rights a call uses. AddServiceClient asks for it, so nobody can forget the question: a service that works for a user must
/// not fall back to its own rights without anybody noticing (the confused deputy, Lab 16).
/// </summary>
public abstract record CallAs
{
    private CallAs() { }

    /// <summary>The answer is the same for everybody, and anybody may have it.</summary>
    public static readonly CallAs Nobody = new Anonymous();

    /// <summary>The neighbour must know WHO is asking: the token of the user is exchanged for one that opens only this neighbour.</summary>
    public static CallAs TheUser(string scope) => new User(scope);

    /// <summary>The neighbour does not care about the user, or there is none: a message, a job, a decision made three days ago.</summary>
    public static CallAs Ourselves(string scope) => new Service(scope);

    internal sealed record Anonymous : CallAs;
    internal sealed record User(string Scope) : CallAs;
    internal sealed record Service(string Scope) : CallAs;
}

/// <summary>Outside the retries and the time limits of the call: all attempts use one token, and Keycloak's time is not the neighbour's.</summary>
internal sealed class TokenHandler(string audience, CallAs who, TokenClient tokens, IHttpContextAccessor accessor) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var token = who is CallAs.User user
            ? await tokens.OnBehalfOfAsync(await UserTokenAsync(), audience, user.Scope, ct)
            : await tokens.AsMyselfAsync(((CallAs.Service)who).Scope, ct);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await base.SendAsync(request, ct);
    }

    private async Task<string> UserTokenAsync() =>
        (accessor.HttpContext is { } http ? await http.GetTokenAsync("access_token") : null)
        ?? throw new InvalidOperationException($"There is no user here whose rights could be used to call {audience}.");
}
