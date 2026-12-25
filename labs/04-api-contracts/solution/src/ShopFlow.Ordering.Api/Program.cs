using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Asp.Versioning;
using ShopFlow.Ordering.Api;

// dotnet run --project src/ShopFlow.Ordering.Api -- --urls http://localhost:5140
var builder = WebApplication.CreateBuilder(args);
var services = builder.Services;

services.AddNpgsqlDataSource(builder.Configuration.GetConnectionString("Ordering")!);
services.AddScoped<DbSession>();
services.AddScoped<OrderStore>();
services.AddSingleton<Telemetry>();
services.AddSingleton(FaultPointsFrom(builder.Configuration));

var idempotency = builder.Configuration.GetSection("Idempotency").Get<IdempotencyOptions>() ?? new();
services.AddSingleton(idempotency);
if (idempotency.Mode is IdempotencyMode.OneTransaction) services.AddScoped<IIdempotency, OneTransaction>();
else services.AddScoped<IIdempotency, CheckThenWrite>();
services.AddSingleton<DatabaseSetup>();
// The build starts this app once, without a database, to write the OpenAPI documents (see the .csproj).
if (Assembly.GetEntryAssembly()?.GetName().Name != "GetDocument.Insider")
    services.AddHostedService(s => s.GetRequiredService<DatabaseSetup>());

services.AddProblemDetails();
services.AddValidation();
services.Configure<RouteHandlerOptions>(o => o.ThrowOnBadRequest = false);
services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.NumberHandling = JsonNumberHandling.Strict;   // otherwise the contract says "number or string"
    o.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false));
});

services.AddApiVersioning(o =>
{
    o.ReportApiVersions = true;   // api-supported-versions / api-deprecated-versions
    // v1 leaves in public: RFC 9745 says since when it is deprecated, RFC 8594 when it stops answering.
    o.Policies.Deprecate(1.0).Effective(Utc(2026, 12, 1)).Link("https://developers.shopflow.example/orders/v1-to-v2").Title("Moving from v1 to v2").Type("text/html");
    o.Policies.Sunset(1.0).Effective(Utc(2027, 6, 30)).Link("https://developers.shopflow.example/orders/v1-to-v2").Title("Moving from v1 to v2").Type("text/html");
}).AddApiExplorer(o =>
{
    o.GroupNameFormat = "'v'V";            // documents are called v1 and v2
    o.SubstituteApiVersionInUrl = true;    // /v1/orders, not /v{version}/orders
}).AddOpenApi();

builder.WebHost.ConfigureKestrel(k => k.Limits.MaxRequestBodySize = 64 * 1024);   // the body is hashed in memory

var app = builder.Build();
app.UseExceptionHandler();
app.UseStatusCodePages();   // an empty 400 or 404 gets a ProblemDetails body
app.Use((context, next) =>
{
    if (context.GetEndpoint()?.Metadata.GetMetadata<ApiVersionMetadata>() is not null)
        app.Services.GetRequiredService<Telemetry>().Request(context.RequestedApiVersion);
    return next(context);
});
app.UseMiddleware<IdempotencyMiddleware>();
app.MapOpenApi().WithDocumentPerVersion();
app.MapGet("/health", () => "ok").ExcludeFromDescription();
app.MapOrders();
app.Run();

// Effective(2027, 6, 30) would mean midnight in the time zone of the SERVER: another date on your laptop than in the cloud.
static DateTimeOffset Utc(int year, int month, int day) => new(year, month, day, 0, 0, 0, TimeSpan.Zero);

// Break & Fix from the command line: --Faults:WorkMs=50 makes the handler slower, --Faults:CrashAfterInsert=true kills the process.
static FaultPoints FaultPointsFrom(IConfiguration configuration)
{
    var faults = new FaultPoints();
    if (configuration.GetValue<int>("Faults:WorkMs") is > 0 and var ms) faults.BeforeInsert = () => Task.Delay(ms);
    if (configuration.GetValue<bool>("Faults:CrashAfterInsert")) faults.AfterInsert = () => { Process.GetCurrentProcess().Kill(); return Task.Delay(-1); };
    return faults;
}

public partial class Program;
