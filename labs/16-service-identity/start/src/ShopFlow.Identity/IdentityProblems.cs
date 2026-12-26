using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace ShopFlow.Identity;

/// <summary>Keycloak has answered "no".</summary>
/// <param name="error">The code of RFC 6749, for example invalid_scope.</param>
public sealed class TokenRefusedException(string error, string? description) : Exception($"No token: {error} ({description})")
{
    /// <summary>These are mistakes in OUR configuration. Everything else is about the token of the user.</summary>
    public bool IsOurMistake => error is "invalid_client" or "unauthorized_client" or "invalid_scope" or "unsupported_grant_type";
}

/// <summary>Keycloak has not answered. Nobody knows whether the answer would be yes, so it is no for now.</summary>
public sealed class IdentityProviderAwayException(Exception? cause = null) : Exception("The identity provider does not answer", cause);

public sealed class IdentityProblems(ILogger<IdentityProblems> log) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext http, Exception exception, CancellationToken ct)
    {
        (int Status, string? Title) problem = exception switch
        {
            IdentityProviderAwayException => (503, "Nobody can prove right now who is asking. Try again."),
            TokenRefusedException { IsOurMistake: false } => (401, "Your sign-in is not accepted any more. Sign in again."),
            TokenRefusedException => (500, "This service is not allowed to do its work"),
            _ => default,
        };
        if (problem.Status == 0) return false;

        log.LogWarning("{Problem}", exception.Message);   // never the token itself: whoever reads the log could use it
        if (problem.Status == 503) http.Response.Headers.RetryAfter = "5";
        http.Response.StatusCode = problem.Status;
        await http.Response.WriteAsJsonAsync(new { status = problem.Status, title = problem.Title }, ct);
        return true;
    }
}
