using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ShopFlow.Access;

public static class AccessSetup
{
    public static IHostApplicationBuilder AddAccess(this IHostApplicationBuilder builder)
    {
        // WHO is calling is the subject of Lab 16. Here a header says it, and nobody checks it.
        if (!builder.Environment.IsDevelopment()) throw new InvalidOperationException("The sign-in of this lab believes everybody. Use the tokens of Lab 16.");
        builder.Services.AddAuthentication("lab").AddScheme<AuthenticationSchemeOptions, BelieveTheHeader>("lab", null);
        builder.Services.AddAuthorizationBuilder().SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());

        builder.Services.AddOptions<AccessOptions>().BindConfiguration("Access");
        builder.Services.AddHttpClient(nameof(AccessClient), (services, http) => http.Timeout = services.GetRequiredService<IOptions<AccessOptions>>().Value.Timeout);
        builder.Services.AddSingleton(TimeProvider.System).AddSingleton<AccessClient>().AddSingleton<Decisions>();
        builder.Services.AddProblemDetails().AddExceptionHandler<NoAnswerIs503>();
        return builder;
    }

    /// <summary>The user under the name that OpenFGA knows.</summary>
    public static string AccessId(this ClaimsPrincipal user) => $"user:{user.Identity!.Name}";

    private sealed class BelieveTheHeader(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logs, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logs, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var name = Request.Headers["X-User"].ToString();
            // An id goes into tuples, where ':', '#', '*' and spaces mean something. "user:*" would be everybody.
            if (name.Length is 0 or > 50 || !name.All(c => char.IsAsciiLetterOrDigit(c) || c == '-')) return Task.FromResult(AuthenticateResult.NoResult());
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity([new(ClaimTypes.Name, name)], Scheme.Name)), Scheme.Name)));
        }
    }

    private sealed class NoAnswerIs503(ILogger<NoAnswerIs503> log) : IExceptionHandler
    {
        public async ValueTask<bool> TryHandleAsync(HttpContext http, Exception exception, CancellationToken ct)
        {
            if (exception is not AccessUnavailableException) return false;
            log.LogError(exception, "Cannot decide whether {User} may {Method} {Path}", http.User.Identity?.Name, http.Request.Method, http.Request.Path);
            http.Response.Headers.RetryAfter = "5";
            await Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "Permissions cannot be checked right now").ExecuteAsync(http);
            return true;
        }
    }
}
