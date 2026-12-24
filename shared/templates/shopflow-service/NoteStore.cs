using Npgsql;

namespace ShopFlow.NewService;

public sealed record Note(Guid Id, string Text);

public sealed class NoteStore(NpgsqlDataSource db)
{
    public const string Schema = "CREATE TABLE IF NOT EXISTS notes (id uuid PRIMARY KEY, text text NOT NULL);";

    public async Task AddAsync(Note note, CancellationToken ct)
    {
        await using var command = db.CreateCommand("INSERT INTO notes VALUES ($1, $2) ON CONFLICT DO NOTHING");
        command.Parameters.AddWithValue(note.Id);
        command.Parameters.AddWithValue(note.Text);
        await command.ExecuteNonQueryAsync(ct);
    }

    public async Task<IReadOnlyList<Note>> ListAsync(CancellationToken ct)
    {
        await using var command = db.CreateCommand("SELECT id, text FROM notes ORDER BY id");
        await using var reader = await command.ExecuteReaderAsync(ct);
        var notes = new List<Note>();
        while (await reader.ReadAsync(ct)) notes.Add(new Note(reader.GetGuid(0), reader.GetString(1)));
        return notes;
    }
}
