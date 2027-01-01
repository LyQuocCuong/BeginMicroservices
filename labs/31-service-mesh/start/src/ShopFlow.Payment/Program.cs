using Npgsql;
using ShopFlow.Payment;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddProblemDetails();
builder.Services.AddSingleton(_ => NpgsqlDataSource.Create(builder.Configuration.GetConnectionString("payment") ?? throw new InvalidOperationException("ConnectionStrings:payment is missing")));
builder.Services.AddSingleton<Charges>();
builder.Services.AddHostedService<CreateTables>();

var app = builder.Build();
app.UseExceptionHandler();
app.MapGet("/health", () => "ok");

app.MapPut("/charges/{order:guid}", async (Guid order, Charge charge, Charges charges, ILogger<Charges> log) =>
{
    log.LogInformation("charge {Order}", order);                       // one line for each call that arrives. "lab.ps1 order" counts them.
    if (charge.Card == Charge.BankIsDown) return Results.Problem("The bank does not answer.", statusCode: StatusCodes.Status503ServiceUnavailable);
    // No CancellationToken of the request: a charge that has begun comes to its end, also when the caller has gone away. Cancelling it
    // closes the database connection, and under load opening new ones is what keeps a slow service slow.
    await charges.AddAsync(order, charge, CancellationToken.None);
    return Results.NoContent();
});
app.MapGet("/charges/summary", (Charges charges, CancellationToken ct) => charges.SumAsync(ct));
app.MapPost("/refunds/{order:guid}", async (Guid order, Charges charges, CancellationToken ct) =>
    await charges.RefundAsync(order, ct) ? Results.Ok("refunded") : Results.NotFound());

app.Run();
