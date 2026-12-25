namespace ShopFlow.Web.Bff;

/// <summary>The backend of ONE client, the web shop. The web team owns it and shapes it after its own pages.</summary>
public static class BffApp
{
    public static WebApplication Create(string[] args)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = args, ContentRootPath = AppContext.BaseDirectory });
        builder.Services.AddHttpClient<OrderingClient>(http => http.BaseAddress = Address("Ordering"));
        builder.Services.AddHttpClient<CatalogClient>(http => http.BaseAddress = Address("Catalog"));
        builder.Services.AddHttpClient<ShippingClient>(http => http.BaseAddress = Address("Shipping"));
        builder.Services.AddTransient<OrderPageComposer>();
        builder.Services.AddSingleton(new PageBudget(
            Order: TimeSpan.FromMilliseconds(builder.Configuration.GetValue("Budget:OrderMs", 2000)),
            Section: TimeSpan.FromMilliseconds(builder.Configuration.GetValue("Budget:SectionMs", 300))));
        var app = builder.Build();

        app.MapGet("/health", () => "ok");
        app.MapGet("/web/orders/{id:int}", async (int id, OrderPageComposer composer, HttpResponse response, CancellationToken ct) =>
        {
            try
            {
                if (await composer.ComposeAsync(id, ct) is not { } page) return Results.NotFound();
                // A page with holes must not be cached and shown long after the service has recovered.
                if (!page.IsComplete) response.Headers.CacheControl = "no-store";
                return Results.Ok(page);
            }
            catch (OrderUnavailableException)
            {
                return Results.Problem("The order cannot be shown right now.", statusCode: StatusCodes.Status503ServiceUnavailable);
            }
        });
        return app;

        Uri Address(string service) => new(builder.Configuration[$"Services:{service}"]
            ?? throw new InvalidOperationException($"Services:{service} is not configured"));
    }
}
