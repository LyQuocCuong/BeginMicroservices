using Npgsql;
using ShopFlow.Shop;
using ShopFlow.Shop.Releases;

var builder = WebApplication.CreateBuilder(args);
builder.Logging.SetMinimumLevel(LogLevel.Critical);
builder.Services.AddNpgsqlDataSource(builder.Configuration.GetConnectionString("Shop")
    ?? "Host=localhost;Port=22354;Database=shop;Username=postgres;Password=postgres;Maximum Pool Size=20;Timeout=5");
builder.Services.AddSingleton<Catalog>();
builder.Services.AddSingleton<PriceFeed>();
builder.Services.AddHostedService(services => services.GetRequiredService<PriceFeed>());

// Four releases of the same service. Each one has added a single thing to the product page.
// TODO Lab 23 (1) amber, (2) blue, (3) coral, (4) dune: each one has a fault. Find it from OUTSIDE first, with the tools of the README.
//                 Write the postmortem in docs/postmortems, and only then open Releases/ and repair it.
switch (builder.Configuration["RELEASE"])
{
    case "amber": builder.Services.AddScoped<IPageExtra, LivePrice>(); break;
    case "blue": builder.Services.AddHttpClient<IPageExtra, Stars>(c => c.BaseAddress = new(builder.Configuration["REVIEWS"] ?? "http://localhost:5339")); break;
    case "coral": builder.Services.AddScoped<IPageExtra, Stock>(); break;
    case "dune": builder.Services.AddSingleton<PriceHistory>().AddHostedService<PriceHistoryRecorder>().AddScoped<IPageExtra, PriceChart>(); break;
    default: builder.Services.AddScoped<IPageExtra, Nothing>(); break;
}

var app = builder.Build();
await Database.CreateAsync(app.Services.GetRequiredService<NpgsqlDataSource>());

app.MapGet("/health", () => Results.Ok());
app.MapGet("/products/{id:int}", async (int id, Catalog catalog, IPageExtra extra, CancellationToken ct) =>
    await catalog.FindAsync(id, ct) is { } product
        ? Results.Content($"<h1>{product.Name}</h1><p>{product.Price}</p>{await extra.RenderAsync(product, ct)}", "text/html")
        : Results.NotFound());

app.Run();

public partial class Program;
