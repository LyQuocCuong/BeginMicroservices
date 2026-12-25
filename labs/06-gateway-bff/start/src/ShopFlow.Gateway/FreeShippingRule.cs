using System.Text.Json.Nodes;

namespace ShopFlow.Gateway;

/// <summary>Marketing, October: "free shipping from 500,000, please. The gateway team can do it by Friday."</summary>
public sealed class FreeShippingRule(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        if (!context.Request.Path.StartsWithSegments("/api/orders")) { await next(context); return; }

        var original = context.Response.Body;
        using var buffer = new MemoryStream();
        context.Response.Body = buffer;
        try { await next(context); }
        finally { context.Response.Body = original; }

        var body = buffer.ToArray();
        if (context.Response.StatusCode == StatusCodes.Status200OK && JsonNode.Parse(body) is JsonObject order
            && order["total"]?.GetValue<decimal>() >= 500_000m)
        {
            order["shippingFee"] = 0;
            context.Response.ContentLength = null;
            await context.Response.WriteAsync(order.ToJsonString());
            return;
        }
        await context.Response.Body.WriteAsync(body);
    }
}
