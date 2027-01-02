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
            // TODO Lab 34 (6): "With the limits on, the order page was refused: a list without a size. Like this it works." Does it?
            .AddGraphQLGatewayServer(disableDefaultSecurity: true)
            .AddFileSystemConfiguration(config["Gateway"] ?? "gateway.far")
            .ConfigureSchemaServices((_, services) => services.AddSingleton<IOperationDocumentStorage>(documents))
            .UsePersistedOperationPipeline()
            .AddHttpRequestInterceptor(_ => new WhoMayAskAnything(config))
            // TODO Lab 34 (6): three limits. What the services pay (cost), how deep (execution depth), and what the gateway pays to make a plan.
            .ModifyRequestOptions(o =>
            {
                o.ExecutionTimeout = TimeSpan.FromSeconds(5);
                // TODO Lab 34 (5): our clients send the id of a document in operations/. But everybody else can send any text, and it runs.
                // Let only the documents of operations/ run, and for a partner with a key his own text too (WhoMayAskAnything, below).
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
        // TODO Lab 34 (5): request.AllowNonPersistedOperation() for a partner with a key that we know (config: PartnerKeys).
        return base.OnCreateAsync(context, executor, request, ct);
    }
}
