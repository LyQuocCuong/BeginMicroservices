using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Web;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using ShopFlow.ServiceDefaults.Identity;

namespace ShopFlow.Tests;

/// <summary>
/// Stands in for Keycloak: the services check these tokens with their real code, only the keys are ours. That the REALM hands out the
/// right tokens is another question; RealmTests and AppHost.Tests ask it.
/// </summary>
public static class TestIdentity
{
    public const string Issuer = "http://127.0.0.1:1/realms/shopflow";
    private static readonly RsaSecurityKey Key = new(RSA.Create(2048)) { KeyId = "test" };

    public static string Token(string audience, string scope, string? role = null, string user = "lan") => new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
    {
        Issuer = Issuer, Audience = audience, TokenType = "at+jwt", Expires = DateTime.UtcNow.AddMinutes(5),
        Claims = new Dictionary<string, object> { ["sub"] = user, ["scope"] = scope, ["roles"] = role is null ? [] : new[] { role } },
        SigningCredentials = new(Key, SecurityAlgorithms.RsaSha256),
    });

    /// <summary>All further requests of this client come from this person, with a token made for this service.</summary>
    public static ServiceHost SignIn(this ServiceHost host, string scope, string? role = null, string user = "lan")
    {
        host.Client.DefaultRequestHeaders.Authorization = new("Bearer", Token(host.Services.GetRequiredService<ServiceIdentity>().Name, scope, role, user));
        return host;
    }

    public static void Trust(IServiceCollection services) => services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
    {
        var configuration = new OpenIdConnectConfiguration { Issuer = Issuer };
        configuration.SigningKeys.Add(Key);
        options.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(configuration);
    });

    /// <summary>The token endpoint. The "tokens" say how they were asked for: "for lan to ordering: orders.read" or "own: stock.read".</summary>
    internal sealed class Endpoint(HttpMessageHandler network) : DelegatingHandler(network)
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (!request.RequestUri!.AbsoluteUri.StartsWith(Issuer, StringComparison.Ordinal)) return await base.SendAsync(request, ct);
            var form = HttpUtility.ParseQueryString(await request.Content!.ReadAsStringAsync(ct));
            var token = form["subject_token"] is { } user
                ? $"for {new JsonWebToken(user).Subject} to {form["audience"]}: {form["scope"]}"
                : $"own: {form["scope"]}";
            return new() { Content = JsonContent.Create(new { access_token = token, expires_in = 300 }) };
        }
    }
}
