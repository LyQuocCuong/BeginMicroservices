using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace ShopFlow.ServiceDefaults.Identity;

/// <summary>Keycloak has answered "no".</summary>
/// <param name="error">The code of RFC 6749, for example invalid_scope.</param>
public sealed class TokenRefusedException(string error, string? description) : Exception($"No token: {error} ({description})")
{
    /// <summary>These are mistakes in OUR configuration. Everything else is about the token of the user.</summary>
    public bool IsOurMistake => error is "invalid_client" or "unauthorized_client" or "invalid_scope" or "unsupported_grant_type";
}

/// <summary>
/// Keycloak has not answered. Nobody knows whether the answer would be yes, so it is no for now. For the caller it is the same as a
/// neighbour that does not answer, so it is caught in the same places.
/// </summary>
public sealed class IdentityProviderAwayException(Exception? cause = null) : HttpRequestException("The identity provider does not answer", cause);

internal sealed class IdentityProblems(ILogger<IdentityProblems> log) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext http, Exception exception, CancellationToken ct)
    {
        if (exception is not (TokenRefusedException or IdentityProviderAwayException)) return false;
        log.LogWarning("{Problem}", exception.Message);   // never the token itself: whoever reads the log could use it

        if (exception is IdentityProviderAwayException) await NobodyCanTellAsync(http);
        else if (exception is TokenRefusedException { IsOurMistake: true }) await SayAsync(http, 500, "This service is not allowed to do its work");
        else await SayAsync(http, 401, "Your sign-in is not accepted any more. Sign in again.");
        return true;
    }

    public static Task NobodyCanTellAsync(HttpContext http)
    {
        http.Response.Headers.RetryAfter = "5";
        return SayAsync(http, 503, "Nobody can prove right now who is asking. Try again.");
    }

    private static Task SayAsync(HttpContext http, int status, string title) =>
        Results.Problem(title: title, statusCode: status).ExecuteAsync(http);
}
