using System.Security.Claims;
using Npgsql;
using ShopFlow.Access;
using ShopFlow.Staff;

// Knows who works where. This is the source of truth; what OpenFGA has is a copy that RelationSync keeps up to date.
var builder = WebApplication.CreateBuilder(args);
builder.AddAccess();
builder.Services.AddNpgsqlDataSource(builder.Configuration.GetConnectionString("Database")!);
builder.Services.AddSingleton<StaffBook>().AddSingleton<RelationSync>();
if (builder.Configuration.GetValue("Sync:Automatic", true)) builder.Services.AddHostedService(services => services.GetRequiredService<RelationSync>());

var app = builder.Build();
await app.Services.GetRequiredService<StaffBook>().CreateAsync();
app.UseExceptionHandler();
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/health", () => "ok").AllowAnonymous();
app.MapGet("/sync", (RelationSync sync, CancellationToken ct) => sync.StateAsync(ct));

// Whoever can give permissions can give them to a friend. So this door has the strictest check of all.
app.MapPost("/assignments", async (Assignment wanted, ClaimsPrincipal user, StaffBook book, Decisions decisions, CancellationToken ct) =>
{
    if (wanted.Mistake is { } mistake) return Results.Problem(statusCode: 400, title: mistake);
    if (!await MayAssignAsync(user, wanted.Place, decisions, ct)) return Results.Forbid();
    return await book.GrantAsync(wanted, ct) ? Results.Accepted() : Results.Problem(statusCode: 409, title: "That is already so. To change the end, revoke it first");
});

app.MapDelete("/assignments", async (string person, string job, string place, ClaimsPrincipal user, StaffBook book, Decisions decisions, CancellationToken ct) =>
{
    if (!await MayAssignAsync(user, place, decisions, ct)) return Results.Forbid();
    return await book.RevokeAsync(new(person, job, place), ct) ? Results.Accepted() : Results.NotFound();
});

// OpenFGA against our own table, for the day when somebody has changed something by hand.
app.MapPost("/sync/reconcile", async (ClaimsPrincipal user, RelationSync sync, Decisions decisions, CancellationToken ct) =>
    await decisions.CanAsync(user.AccessId(), "director", "region:vietnam", Freshness.Now, ct) ? Results.Ok(await sync.ReconcileAsync(ct)) : Results.Forbid());

app.Run();

static Task<bool> MayAssignAsync(ClaimsPrincipal user, string place, Decisions decisions, CancellationToken ct) =>
    decisions.CanAsync(user.AccessId(), "can_assign", place, Freshness.Now, ct);
