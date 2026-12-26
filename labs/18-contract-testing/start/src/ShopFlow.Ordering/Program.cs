using ShopFlow.Ordering;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddHttpClient<CatalogClient>(c => c.BaseAddress = new Uri(builder.Configuration["Catalog:Url"]!));
builder.Services.AddSingleton(TimeProvider.System)
    .AddSingleton(new OrderEvents(builder.Configuration["Ordering:Change"]))   // lab device, see Change.cs
    .AddSingleton<OrderBook>();
builder.Services.AddProblemDetails();

var app = builder.Build();
app.UseExceptionHandler();
app.MapPost("/orders", async (PlaceOrder request, OrderBook book, CancellationToken ct) =>
    await book.PlaceAsync(request, ct) is { Order: { } order }
        ? Results.Created($"/orders/{order.Id}", order)
        : Results.Problem("This product cannot be ordered.", statusCode: 422));
app.MapGet("/outbox", (OrderBook book) => Results.Text($"[{string.Join(",\n", book.Outbox)}]", "application/json"));
app.Run();

namespace ShopFlow.Ordering { public sealed class OrderingApp; }
