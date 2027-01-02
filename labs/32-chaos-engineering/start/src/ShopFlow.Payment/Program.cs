using Npgsql;
using ShopFlow.Payment;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddProblemDetails();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton(_ => NpgsqlDataSource.Create(builder.Configuration.GetConnectionString("payments") ?? throw new InvalidOperationException("ConnectionStrings:payments is missing")));
builder.Services.AddSingleton<Charges>();
builder.Services.AddHostedService<CreateTables>();

var app = builder.Build();
app.UseExceptionHandler();
app.MapGet("/health", () => "ok");

app.MapPut("/charges/{order:guid}", async (Guid order, Charge charge, HttpRequest request, Charges charges, TimeProvider clock) =>
{
    // Nobody waits for this answer any more, so do not begin with it.
    if (Deadline.Left(request.Headers, clock) <= TimeSpan.Zero) return Results.Problem("Too late.", statusCode: StatusCodes.Status504GatewayTimeout);
    await charges.AddAsync(order, charge);
    return Results.NoContent();
});

app.Run();
