using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using ShopFlow.Identity;

namespace ShopFlow.Lab16.Tests;

/// <summary>An issuer under our control: it makes the tokens Keycloak would never give out. No container needed.</summary>
public static class ForgedIssuer
{
    public const string Name = "http://issuer.test/realms/shopflow";
    private static readonly RsaSecurityKey Key = new(RSA.Create(2048)) { KeyId = "ours" };
    private static readonly RsaSecurityKey Stranger = new(RSA.Create(2048)) { KeyId = "ours" };

    public static string Token(string audience = "payment", string scope = "", string[]? roles = null, string azp = "ordering",
        string type = "at+jwt", string issuer = Name, int minutes = 5, bool strangerSigns = false) =>
        new JsonWebTokenHandler { SetDefaultTimesOnTokenCreation = false }.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = issuer, Audience = audience, TokenType = type,
            IssuedAt = DateTime.UtcNow.AddHours(-1), Expires = DateTime.UtcNow.AddMinutes(minutes),
            Claims = new Dictionary<string, object> { ["sub"] = "u-1", ["azp"] = azp, ["scope"] = scope, ["roles"] = roles ?? [] },
            SigningCredentials = new(strangerSigns ? Stranger : Key, SecurityAlgorithms.RsaSha256),
        });

    /// <summary>A service that trusts this issuer, with the security of the lab and the given endpoints.</summary>
    public static async Task<WebApplication> StartAsync(Action<WebApplication> endpoints, string audience = "payment")
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Development" });
        builder.WebHost.UseTestServer();
        builder.Configuration["Auth:Authority"] = Name;
        builder.Configuration["Auth:Audience"] = audience;
        builder.AddServiceAuthentication();
        builder.Services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, Trust);
        var app = builder.Build();
        app.UseExceptionHandler();
        app.UseAuthentication();
        app.UseAuthorization();
        endpoints(app);
        await app.StartAsync();
        return app;
    }

    public static void Trust(JwtBearerOptions options)
    {
        var configuration = new OpenIdConnectConfiguration { Issuer = Name };
        configuration.SigningKeys.Add(Key);
        options.ConfigurationManager = new Microsoft.IdentityModel.Protocols.StaticConfigurationManager<OpenIdConnectConfiguration>(configuration);
    }
}
