using System.Diagnostics;
using Npgsql;
using ShopFlow.Shop;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddNpgsqlDataSource(builder.Configuration.GetConnectionString("Shop") ?? "Host=localhost;Port=22254;Database=shop;Username=postgres;Password=postgres");
builder.Services.AddSingleton<Checkout>();
builder.Services.AddSingleton<Catalog>();
builder.Services.AddSingleton<InvoiceCounterMeter>();
builder.Services.AddSingleton<IPayments>(new FakePayments(TimeSpan.FromMilliseconds(builder.Configuration.GetValue("Payment:Milliseconds", 300))));

var app = builder.Build();
await Database.CreateAsync(app.Services.GetRequiredService<NpgsqlDataSource>());

// A pause that hits everybody: a long garbage collection, a table lock, a virtual machine that moves. Only for the drill about lost samples.
var frozenUntil = DateTime.MinValue;
app.Use(async (context, next) =>
{
    if (!context.Request.Path.StartsWithSegments("/admin") && frozenUntil - DateTime.UtcNow is { Ticks: > 0 } wait) await Task.Delay(wait);
    await next();
});

app.MapGet("/products", (int? page, Catalog catalog, CancellationToken ct) => catalog.PageAsync(page ?? 0, ct));
app.MapGet("/products/{id:int}", async (int id, Catalog catalog, CancellationToken ct) => await catalog.ProductAsync(id, ct) is { } html ? Results.Content(html, "text/html") : Results.NotFound());
app.MapPost("/cart", async (CartLine line, Catalog catalog, CancellationToken ct) => { await catalog.AddToCartAsync(line, ct); return Results.NoContent(); });
app.MapPost("/checkout", async (CheckoutRequest request, Checkout checkout, CancellationToken ct) =>
    await checkout.RunAsync(request, ct) is { Paid: true } result ? Results.Ok(result) : Results.UnprocessableEntity(new { error = "The bank said no" }));

app.MapGet("/admin/health", () => Results.Ok());
app.MapGet("/admin/counters", (InvoiceCounterMeter meter) => new Counters(Process.GetCurrentProcess().TotalProcessorTime.TotalSeconds, meter.Seconds, meter.Times));
app.MapPut("/admin/freeze/{milliseconds:int}", (int milliseconds) => { frozenUntil = DateTime.UtcNow.AddMilliseconds(milliseconds); });

app.Run();

/// <summary>What this replica has used since it started. The capacity plan needs seconds, not percent.</summary>
public sealed record Counters(double CpuSeconds, double CounterHeldSeconds, long CounterHeldTimes);

public partial class Program;
