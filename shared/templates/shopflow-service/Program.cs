using ShopFlow.NewService;
using ShopFlow.ServiceDefaults;

var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();
builder.AddServiceDatabase(NoteStore.Schema);   // no database? delete this line and NoteStore.cs
builder.Services.AddSingleton<NoteStore>();

var app = builder.Build();
app.UseServiceDefaults();

// A working example to replace with the first real endpoint of this service.
app.MapGet("/notes", (NoteStore notes, CancellationToken ct) => notes.ListAsync(ct));
app.MapPost("/notes", async (Note note, NoteStore notes, CancellationToken ct) =>
{
    await notes.AddAsync(note, ct);
    return Results.Created($"/notes/{note.Id}", note);
});

app.Run();
