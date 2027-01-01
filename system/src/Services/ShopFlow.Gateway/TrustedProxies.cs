using System.Net;
using Microsoft.AspNetCore.HttpOverrides;

namespace ShopFlow.Gateway;

/// <summary>
/// Behind a load balancer every caller has the same address, its own, and all anonymous customers of the world would share one limit.
/// The real one is in X-Forwarded-For, where anybody can write what he likes. So we believe it only when it comes from
/// <c>TrustedProxies</c> ("10.244.0.0/16"), and only the last entry, which that proxy has added itself.
/// </summary>
public static class TrustedProxies
{
    public static void AddTrustedProxies(this WebApplicationBuilder builder) => builder.Services.Configure<ForwardedHeadersOptions>(options =>
    {
        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        options.ForwardLimit = 1;
        options.KnownProxies.Clear();       // the default trusts this machine
        options.KnownIPNetworks.Clear();
        foreach (var network in (builder.Configuration["TrustedProxies"] ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(network));
        // Two empty lists mean "trust everybody". Without a proxy nobody is to be believed.
        if (options.KnownIPNetworks.Count == 0) options.ForwardedHeaders = ForwardedHeaders.None;
    });
}
