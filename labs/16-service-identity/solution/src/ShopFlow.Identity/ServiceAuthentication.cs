using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace ShopFlow.Identity;

/// <param name="Authority">Who we believe: the issuer of the tokens. Its public keys are read from there.</param>
/// <param name="Audience">Our own name. A token that is meant for somebody else is worthless here.</param>
/// <param name="ClientId">Only for a service that calls others.</param>
public sealed record AuthOptions(string Authority, string Audience, string? ClientId = null, string? ClientSecret = null);

public static class ServiceAuthentication
{
    /// <summary>Every service checks every request by itself. That the caller is "inside the network" proves nothing.</summary>
    public static void AddServiceAuthentication(this IHostApplicationBuilder builder)
    {
        var auth = builder.Configuration.GetSection("Auth").Get<AuthOptions>()
            ?? throw new InvalidOperationException("The section Auth is missing in the configuration");
        builder.Services.AddSingleton(auth);

        builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
        {
            options.Authority = auth.Authority;
            options.Audience = auth.Audience;
            options.RequireHttpsMetadata = !builder.Environment.IsDevelopment();
            options.MapInboundClaims = false;   // keep the names of the token: "sub", not a long URI from the days of SOAP
            options.TokenValidationParameters.RoleClaimType = "roles";
            // An ID token has the same issuer and the same signature. It says who signed in, it is not a permission to call an API.
            options.TokenValidationParameters.ValidTypes = ["at+jwt"];
        });

        // Deny by default: an endpoint somebody adds tomorrow, without a thought about security, is closed and not open.
        builder.Services.AddAuthorizationBuilder()
            .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());

        builder.Services.AddProblemDetails();
        builder.Services.AddExceptionHandler<IdentityProblems>();
    }

    /// <summary>What the calling SERVICE was allowed to ask for. OAuth puts all scopes into one claim, with spaces between them.</summary>
    public static TBuilder RequireScope<TBuilder>(this TBuilder endpoint, string scope) where TBuilder : IEndpointConventionBuilder =>
        endpoint.RequireAuthorization(policy => policy.RequireAuthenticatedUser()
            .RequireAssertion(context => context.User.HasScope(scope)));

    /// <summary>What the USER may do. A service that works on its own account has no role, so it never gets through here.</summary>
    public static TBuilder RequireUserRole<TBuilder>(this TBuilder endpoint, string role) where TBuilder : IEndpointConventionBuilder =>
        endpoint.RequireAuthorization(policy => policy.RequireAuthenticatedUser().RequireRole(role));

    public static bool HasScope(this ClaimsPrincipal user, string scope) =>
        user.FindFirstValue("scope")?.Split(' ').Contains(scope, StringComparer.Ordinal) ?? false;

    /// <summary>The service that sent the request: "azp", the client the token was issued to.</summary>
    public static string CallingService(this ClaimsPrincipal user) => user.FindFirstValue("azp") ?? "unknown";

    /// <summary>The person behind the request. An id, not a name: this ends up in logs.</summary>
    public static string Subject(this ClaimsPrincipal user) => user.FindFirstValue("sub") ?? "unknown";
}
