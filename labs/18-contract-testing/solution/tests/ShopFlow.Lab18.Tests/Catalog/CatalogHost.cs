using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using ShopFlow.Catalog;

namespace ShopFlow.Lab18.Tests.Catalog;

/// <summary>
/// The real Catalog on a real port, because the verifier is native code and cannot call an in-memory TestServer.
/// The door /provider-states exists only here, not in the service: it puts the data on the shelf that a contract asks for.
/// </summary>
public sealed class CatalogHost : WebApplicationFactory<CatalogApp>
{
    private readonly string? change;

    public CatalogHost(string? change = null) { this.change = change; UseKestrel(0); StartServer(); }

    public Uri Url => ClientOptions.BaseAddress;
    public Shelf Shelf => Services.GetRequiredService<Shelf>();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        if (change is not null) builder.UseSetting("Catalog:Change", change);
        builder.ConfigureServices(s => s.AddSingleton<IStartupFilter, StatesDoor>());
    }

    private sealed record StateRequest(string? State, string? Action);

    private sealed class StatesDoor : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Map("/provider-states", door => door.Run(async http =>
            {
                var request = await http.Request.ReadFromJsonAsync<StateRequest>();
                if (Prepare(http.RequestServices.GetRequiredService<Shelf>(), request?.State)) return;
                // Not a 500: the verifier tries again after a 5xx, longer and longer, and one missing state then costs two minutes.
                http.Response.StatusCode = StatusCodes.Status400BadRequest;
                await http.Response.WriteAsync($"Nobody taught Catalog the state '{request?.State}'.");
            }));
            next(app);
        };
    }

    private static readonly Product Tea = new("TEA-01", "Oolong tea 500 g", "8931234500017", 199_000, 10, "ForSale");

    /// <summary>One line per sentence after "Given". Data is put in directly, not through the API that is being checked.</summary>
    /// <returns>false when Catalog does not know this state.</returns>
    private static bool Prepare(Shelf shelf, string? state)
    {
        switch (state)
        {
            case null or "": return true;
            case "TEA-01 is for sale": shelf.Put(Tea); return true;
            case "TEA-01 is discontinued": shelf.Put(Tea with { Status = "Discontinued" }); return true;
            case "TEA-01 does not exist": shelf.Remove("TEA-01"); return true;
            default: return false;
        }
    }
}
