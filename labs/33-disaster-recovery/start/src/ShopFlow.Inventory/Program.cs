using Npgsql;
using ShopFlow.Inventory;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddProblemDetails();
builder.Services.AddSingleton(_ => NpgsqlDataSource.Create(builder.Configuration.GetConnectionString("inventory") ?? throw new InvalidOperationException("ConnectionStrings:inventory is missing")));
builder.Services.AddSingleton<Stock>();
builder.Services.AddSingleton<OrderConsumer>();
builder.Services.AddHostedService(services => services.GetRequiredService<OrderConsumer>());

var app = builder.Build();
app.UseExceptionHandler();
app.MapGet("/health", () => "ok");
app.MapGet("/products/{id}", async (string id, Stock stock, CancellationToken ct) => await stock.OnHandAsync(id, ct) is { } onHand ? Results.Ok(new { id, onHand }) : Results.NotFound());
app.MapGet("/books", (DateTimeOffset from, DateTimeOffset to, Stock stock, CancellationToken ct) => stock.BooksAsync(from, to, ct));

// A delivery from a supplier. It has its own number, so the same piece of paper can be entered twice without harm.
app.MapPut("/receipts/{id:guid}", async (Guid id, Receipt receipt, Stock stock) => { await stock.ReceiveAsync(id, receipt); return Results.NoContent(); });

// How many events wait in Kafka. After a restore this is the way that is still to go.
app.MapGet("/lag", (OrderConsumer consumer) => new { waiting = consumer.Waiting(), consumer.Problem });

// For people who repair data. Never with SQL by hand: see Corrections.cs.
app.MapPost("/corrections", async (Correction correction, Stock stock) => correction.Problem is { } problem
    ? Results.Problem(problem, statusCode: StatusCodes.Status400BadRequest)
    : Results.Ok(new { changed = await stock.CorrectAsync(correction) }));
app.MapPost("/corrections/skip-lost-events", async (Approval approval, Stock stock, OrderConsumer consumer) => approval.Problem is { } problem
    ? Results.Problem(problem, statusCode: StatusCodes.Status400BadRequest)
    : Results.Ok(new { skipped = await stock.SkipAsync(consumer.FirstAvailable(), approval) }));

app.Run();

public partial class Program;
