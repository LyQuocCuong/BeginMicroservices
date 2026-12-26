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
            // TODO Lab 16 (1): the audience itself is in appsettings.json of each service. Here: accept only access tokens. Their header
            //   says "typ": "at+jwt". An ID token has the same issuer and the same signature. See TokenValidationParameters.ValidTypes.
        });

        // TODO Lab 16 (2): an endpoint without any policy is open to everybody. Close it: look for SetFallbackPolicy.
        builder.Services.AddAuthorization();

        builder.Services.AddProblemDetails();
        builder.Services.AddExceptionHandler<IdentityProblems>();
    }

    /// <summary>What the calling SERVICE was allowed to ask for. OAuth puts all scopes into one claim, with spaces between them.</summary>
    public static TBuilder RequireScope<TBuilder>(this TBuilder endpoint, string scope) where TBuilder : IEndpointConventionBuilder =>
        // TODO Lab 16 (3): any valid token gets through. Ask for the scope as well, and refuse everybody who has no token. HasScope is below.
        endpoint.RequireAuthorization();

    /// <summary>What the USER may do. A service that works on its own account has no role, so it never gets through here.</summary>
    public static TBuilder RequireUserRole<TBuilder>(this TBuilder endpoint, string role) where TBuilder : IEndpointConventionBuilder =>
        // TODO Lab 16 (4): the role is not checked. The roles are in the claim "roles", and RoleClaimType above already says so.
        endpoint.RequireAuthorization();

    public static bool HasScope(this ClaimsPrincipal user, string scope) =>
        // TODO Lab 16 (3): the claim "scope" is ONE text with spaces between the scopes: "payments.read payments.refund".
        user.FindFirstValue("scope") == scope;

    /// <summary>The service that sent the request: "azp", the client the token was issued to.</summary>
    public static string CallingService(this ClaimsPrincipal user) => user.FindFirstValue("azp") ?? "unknown";

    /// <summary>The person behind the request. An id, not a name: this ends up in logs.</summary>
    public static string Subject(this ClaimsPrincipal user) => user.FindFirstValue("sub") ?? "unknown";
}
