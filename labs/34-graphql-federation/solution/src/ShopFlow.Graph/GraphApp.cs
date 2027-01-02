using HotChocolate.AspNetCore;
using HotChocolate.Execution;
using HotChocolate.PersistedOperations;

namespace ShopFlow.Graph;

/// <summary>One door for all clients. It owns no field and no rule of the business: it reads gateway.far and asks the services.</summary>
public static class GraphApp
{
    public static WebApplication Build(string[] args, Action<WebApplicationBuilder>? configure = null)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning).AddFilter("System.Net.Http", LogLevel.Warning);
        configure?.Invoke(builder);
        var config = builder.Configuration;

        // gateway.far says "http://catalog". Where that is, each environment knows: Services:catalog:http:0. So one archive fits all of them.
        builder.Services.AddServiceDiscovery();
        builder.Services.AddHeaderPropagation(o => o.Headers.Add(CustomerHeader));
        builder.Services.AddHttpClient("fusion").AddHeaderPropagation().AddServiceDiscovery();

        var documents = TrustedDocuments.Load(config["Operations"] ?? Path.Combine(AppContext.BaseDirectory, "operations"));
        builder.Services.AddSingleton(documents);

        builder.Services
            .AddGraphQLGatewayServer()
            .AddFileSystemConfiguration(config["Gateway"] ?? "gateway.far")
            .ConfigureSchemaServices((_, services) => services.AddSingleton<IOperationDocumentStorage>(documents))
            // Without this line OnlyAllowPersistedDocuments below is a wish: nothing in the default pipeline looks at it.
            .UsePersistedOperationPipeline()
            .AddHttpRequestInterceptor(_ => new WhoMayAskAnything(config))
            .ModifyCostOptions(o =>
            {
                o.MaxFieldCost = config.GetValue("Cost:MaxFieldCost", 1_000d);
                o.MaxTypeCost = config.GetValue("Cost:MaxTypeCost", 1_000d);
            })
            .AddMaxExecutionDepthRule(10)
            // Cost is what the services pay. This is what the gateway itself pays to find out whom to ask, and by default it has no end:
            // 14 cheap fields side by side were enough for 5 seconds and 700 MB.
            .ModifyPlannerOptions(o => o.MaxExpandedNodes = config.GetValue("Planner:MaxExpandedNodes", 1_000))
            .ModifyRequestOptions(o =>
            {
                o.ExecutionTimeout = TimeSpan.FromSeconds(5);
                o.PersistedOperations.OnlyAllowPersistedDocuments = true;
                // Partners send text, so the gateway has to read it. WhoMayAskAnything says for whom it runs.
                o.PersistedOperations.AllowDocumentBody = true;
            });

        var app = builder.Build();
        app.UseHeaderPropagation();
        app.MapGraphQLHttp();
        app.MapGraphQLPersistedOperations();
        app.MapGet("/health", () => "ok");
        return app;
    }

    public const string CustomerHeader = "X-Customer-Id";
}

/// <summary>
/// Our own clients may run what is in operations/, and nothing else. A partner with a key may write a query of his own,
/// and that is when the limits on cost and depth have to hold.
/// </summary>
public sealed class WhoMayAskAnything(IConfiguration config) : DefaultHttpRequestInterceptor
{
    public const string Header = "X-Partner-Key";

    public override ValueTask OnCreateAsync(HttpContext context, IRequestExecutor executor, OperationRequestBuilder request, CancellationToken ct)
    {
        var key = context.Request.Headers[Header].ToString();
        if (key.Length > 0 && config.GetSection("PartnerKeys").GetChildren().Any(partner => partner.Value == key)) request.AllowNonPersistedOperation();
        return base.OnCreateAsync(context, executor, request, ct);
    }
}
