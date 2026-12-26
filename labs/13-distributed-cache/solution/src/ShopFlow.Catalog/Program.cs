using ShopFlow.Catalog;

// dotnet run --project src/ShopFlow.Catalog -- --urls http://localhost:5230
var builder = WebApplication.CreateBuilder(args);
var settings = builder.Configuration.GetSection("Catalog").Get<CatalogSettings>()!;
builder.Services.AddCatalog(settings);
var app = builder.Build();

// The shop is busy, not broken: say so in a way that clients, proxies and CDNs understand.
app.Use(async (context, next) =>
{
    try { await next(context); }
    catch (DatabaseBusyException) when (!context.Response.HasStarted)
    {
        context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        context.Response.Headers.RetryAfter = "2";
    }
    catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested) { }   // the customer has left
});
app.MapCatalog();
app.Run();
