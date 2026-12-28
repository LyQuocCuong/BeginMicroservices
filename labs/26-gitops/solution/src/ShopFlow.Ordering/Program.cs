using Npgsql;
using ShopFlow.Ordering;

var builder = WebApplication.CreateSlimBuilder(args);
// In real life every release is a commit of its own. Here one code base plays all of them, so that you can release 1.0, 2.0, ... at will.
var release = Version.Parse(builder.Configuration["Release"] ?? "1.0");
var database = new NpgsqlDataSourceBuilder(builder.Configuration["Database"] ?? "Host=localhost").Build();

// "dotnet ShopFlow.Ordering.dll migrate": the same image, started once as a Job, before the pods.
if (args is ["migrate"])
{
    foreach (var version in await Migrator.Run(database, release, CancellationToken.None)) Console.WriteLine($"Applied {version}");
    Console.WriteLine($"The database is ready for {release}.");
    return;
}

builder.Services.AddSingleton(database);
builder.Services.AddSingleton(OrderStore.For(release, database));
builder.Services.Configure<HostOptions>(o => o.ShutdownTimeout = TimeSpan.FromSeconds(10));

var app = builder.Build();
app.MapGet("/health/live", () => "ok");
app.MapGet("/health/ready", async (NpgsqlDataSource db, CancellationToken ct) =>
{
    await using var command = db.CreateCommand("SELECT 1");
    await command.ExecuteScalarAsync(ct);
    return "ok";
});
app.MapPost("/orders", async (NewOrder order, OrderStore orders, CancellationToken ct) =>
{
    var id = Guid.CreateVersion7();
    await orders.Add(id, order.Contact, ct);
    return Results.Created($"/orders/{id}", new { id, release = release.ToString() });
});
app.MapGet("/orders/{id:guid}", async (Guid id, OrderStore orders, CancellationToken ct) =>
    await orders.Contact(id, ct) is { } contact ? Results.Ok(new { id, contact, release = release.ToString() }) : Results.NotFound());
app.Run();

public sealed record NewOrder(string Contact);
