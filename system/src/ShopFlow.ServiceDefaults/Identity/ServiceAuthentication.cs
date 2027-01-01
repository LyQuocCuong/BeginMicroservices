using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace ShopFlow.ServiceDefaults.Identity;

/// <param name="Name">Our own name: the audience of the tokens we accept, and the client we are when we ask for tokens.</param>
/// <param name="Authority">Who we believe: the issuer of the tokens. Its public keys are read from there.</param>
/// <param name="ClientSecret">Only for a service that calls others.</param>
public sealed record ServiceIdentity(string Name, string Authority, string? ClientSecret);

/// <summary>Every service checks every request by itself (Lab 16). That the caller is inside the network, or came through the gateway, proves nothing.</summary>
public static class ServiceAuthentication
{
    public static void AddServiceAuthentication(this IHostApplicationBuilder builder, string name)
    {
        var authority = builder.Configuration["Auth:Authority"] ?? throw new InvalidOperationException(
            "Auth:Authority is not configured. Start the system with the AppHost, or set Auth__Authority.");
        builder.Services.AddSingleton(new ServiceIdentity(name, authority, builder.Configuration["Auth:ClientSecret"]));
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddSingleton<TokenCache>();
        builder.Services.AddHttpClient<TokenClient>(http => http.Timeout = TimeSpan.FromSeconds(2));

        builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
        {
            options.Authority = authority;
            options.Audience = name;
            // In the cluster Keycloak is asked inside the network, without TLS. That has to be said aloud, it must not happen by accident.
            options.RequireHttpsMetadata = !builder.Environment.IsDevelopment() && !builder.Configuration.GetValue("Auth:AllowHttp", false);
            options.BackchannelTimeout = TimeSpan.FromSeconds(2);   // the default is a minute, and customers wait meanwhile
            options.MapInboundClaims = false;                       // keep the names of the token: "sub", not a long URI
            options.TokenValidationParameters.RoleClaimType = "roles";
            options.TokenValidationParameters.ValidTypes = ["at+jwt"];   // an ID token says who signed in, it is not a permission
            options.Events = new() { OnChallenge = SayWhenItIsOurFaultAsync };
        });

        // Closed by default: an endpoint somebody adds tomorrow, without a thought about security, lets nobody in.
        builder.Services.AddAuthorizationBuilder().SetFallbackPolicy(Known().Build());
        builder.Services.AddExceptionHandler<IdentityProblems>();
    }

    /// <summary>What the calling program was allowed to ask for. OAuth puts all scopes into one claim, with spaces between them.</summary>
    public static TBuilder RequireScope<TBuilder>(this TBuilder endpoint, string scope) where TBuilder : IEndpointConventionBuilder =>
        endpoint.RequireAuthorization(Known().RequireAssertion(context => context.User.HasScope(scope)).Build());

    /// <summary>What the PERSON may do. A service that works on its own account has no role, so it never gets through here.</summary>
    public static TBuilder RequireUserRole<TBuilder>(this TBuilder endpoint, string role) where TBuilder : IEndpointConventionBuilder =>
        endpoint.RequireAuthorization(Known().RequireRole(role).Build());

    public static bool HasScope(this ClaimsPrincipal user, string scope) =>
        user.FindFirstValue("scope")?.Split(' ').Contains(scope, StringComparer.Ordinal) ?? false;

    /// <summary>Who is asking. An id, not a name: it ends up in tables, events and logs.</summary>
    public static string Subject(this ClaimsPrincipal user) => user.FindFirstValue("sub")!;   // Known() has checked it

    private static AuthorizationPolicyBuilder Known() => new AuthorizationPolicyBuilder().RequireAuthenticatedUser().RequireClaim("sub");

    /// <summary>
    /// We started while Keycloak was away and have no keys: every token looks wrong. "401, sign in again" would be a lie, and it
    /// would send all customers to the sign-in page of a Keycloak that is down.
    /// </summary>
    private static async Task SayWhenItIsOurFaultAsync(JwtBearerChallengeContext context)
    {
        if (context.AuthenticateFailure is null) return;   // no token at all: 401 is right
        try { await context.Options.ConfigurationManager!.GetConfigurationAsync(context.HttpContext.RequestAborted); }
        catch (Exception e) when (e is InvalidOperationException or OperationCanceledException or HttpRequestException)
        {
            context.HandleResponse();
            await IdentityProblems.NobodyCanTellAsync(context.HttpContext);
        }
    }
}
