using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using ShopFlow.Gateway;

namespace ShopFlow.Platform.Tests;

/// <summary>Whose address counts for the limit of anonymous callers? Behind Envoy it must not be the one of Envoy, and nobody may choose it himself.</summary>
public sealed class TrustedProxyTests
{
    [Theory]
    [InlineData("10.244.0.0/16", "10.244.1.7", "203.0.113.9", "203.0.113.9")]                  // Envoy tells who it was
    [InlineData("10.244.0.0/16", "10.244.1.7", "1.2.3.4, 203.0.113.9", "203.0.113.9")]         // the customer has invented the first one
    [InlineData("10.244.0.0/16", "198.51.100.3", "203.0.113.9", "198.51.100.3")]               // somebody who came past Envoy
    [InlineData("", "10.244.1.7", "203.0.113.9", "10.244.1.7")]                                // no proxy: nobody is believed
    public async Task Only_a_trusted_proxy_may_say_who_is_calling(string trusted, string from, string header, string expected)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Configuration["TrustedProxies"] = trusted;
        builder.AddTrustedProxies();
        await using var app = builder.Build();
        app.UseForwardedHeaders();
        app.Run(context => context.Response.WriteAsync(context.Connection.RemoteIpAddress!.ToString()));
        await app.StartAsync(TestContext.Current.CancellationToken);

        var answer = await app.GetTestServer().SendAsync(context =>
        {
            context.Connection.RemoteIpAddress = IPAddress.Parse(from);
            context.Request.Headers["X-Forwarded-For"] = header;
        }, TestContext.Current.CancellationToken);
        (await new StreamReader(answer.Response.Body).ReadToEndAsync(TestContext.Current.CancellationToken)).ShouldBe(expected);
    }
}
