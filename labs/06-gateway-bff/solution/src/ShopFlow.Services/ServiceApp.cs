namespace ShopFlow.Services;

/// <summary>Three small services with fixed data. They are the scenery of this lab, not its subject.</summary>
public static class ServiceApp
{
    public static WebApplication Create(string[] args)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = args, ContentRootPath = AppContext.BaseDirectory });
        builder.Services.AddSingleton<Chaos>();
        builder.Services.AddSingleton<OrderDatabase>();
        var app = builder.Build();

        app.MapGet("/health", () => "ok");
        app.MapPost("/chaos/{mode}", (string mode, Chaos chaos) =>
        {
            if (!Enum.TryParse<ChaosMode>(mode, ignoreCase: true, out var parsed)) return Results.BadRequest("ok, fail or slow");
            chaos.Mode = parsed;
            return Results.Ok($"now {parsed}");
        });
        app.Use((context, next) => context.RequestServices.GetRequiredService<Chaos>().ApplyAsync(context, next));

        switch (app.Configuration["service"])
        {
            case "ordering": OrderingApi.Map(app); break;
            case "catalog": CatalogApi.Map(app); break;
            case "shipping": ShippingApi.Map(app); break;
            default: throw new InvalidOperationException("Start with --service ordering, catalog or shipping");
        }
        return app;
    }
}

public enum ChaosMode { Ok, Fail, Slow }

/// <summary>The learner's switch to break a service on purpose: POST /chaos/ok, /chaos/fail or /chaos/slow.</summary>
public sealed class Chaos
{
    public static readonly TimeSpan SlowBy = TimeSpan.FromSeconds(5);

    public ChaosMode Mode { get; set; }

    public async Task ApplyAsync(HttpContext context, RequestDelegate next)
    {
        var protectedPath = context.Request.Path.StartsWithSegments("/chaos") || context.Request.Path.StartsWithSegments("/health");
        if (!protectedPath && Mode == ChaosMode.Fail) { context.Response.StatusCode = StatusCodes.Status500InternalServerError; return; }
        if (!protectedPath && Mode == ChaosMode.Slow)
        {
            try { await Task.Delay(SlowBy, context.RequestAborted); }
            catch (OperationCanceledException) { return; }   // the caller gave up: stop working for it
        }
        await next(context);
    }
}
