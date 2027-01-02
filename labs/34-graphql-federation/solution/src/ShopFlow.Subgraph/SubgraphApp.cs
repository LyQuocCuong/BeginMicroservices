using HotChocolate.AspNetCore;
using HotChocolate.Execution.Configuration;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace ShopFlow.Subgraph;

/// <summary>What the three services have in common: one database of their own, a health check, and a GraphQL endpoint for the gateway.</summary>
public static class SubgraphApp
{
    public static WebApplication Build(
        string name, string[] args, Action<IRequestExecutorBuilder> addTypes, Action<WebApplication> mapRest, Action<WebApplicationBuilder>? configure = null)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning).AddFilter("Npgsql", LogLevel.Warning);
        builder.Configuration.AddInMemoryCollection([new("Database",
            $"Host=localhost;Port=23400;Username=shopflow;Password=shopflow_dev;Database={name.ToLowerInvariant()};Maximum Pool Size=20;Timeout=5;Command Timeout=10")]);
        configure?.Invoke(builder);

        builder.Services.AddNpgsqlDataSource(builder.Configuration["Database"]!);
        builder.Services.AddSingleton<Database>();
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddScoped<Customer>();

        // The limits are at the gateway. This endpoint is for the gateway only: it must never be reachable from outside (see README).
        var graphQL = builder.Services.AddGraphQLServer(name).AddSourceSchemaDefaults()
            .ModifyCostOptions(o => o.EnforceCostLimits = false)
            .RemoveMaxAllowedFieldCycleDepthRule();
        addTypes(graphQL);

        var app = builder.Build();
        app.MapGraphQL(schemaName: name).WithOptions(o => o.Tool.Enable = false);
        app.MapGet("/health", () => "ok");
        app.MapGet("/stats", (Database db) => new { statements = db.Statements });
        mapRest(app);
        return app;
    }
}

/// <summary>
/// Who is asking. The header stands in for a token that the gateway has checked (Lab 16); nobody but the gateway can reach us.
/// </summary>
public sealed class Customer(IHttpContextAccessor http)
{
    public const string Header = "X-Customer-Id";

    public int? Id => int.TryParse(http.HttpContext?.Request.Headers[Header], out var id) ? id : null;
}
