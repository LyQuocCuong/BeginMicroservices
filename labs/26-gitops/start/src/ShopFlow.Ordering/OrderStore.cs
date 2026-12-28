using Npgsql;

namespace ShopFlow.Ordering;

/// <summary>
/// The column "phone" becomes "contact", because customers may now leave an e-mail address instead.
/// </summary>
public abstract class OrderStore(NpgsqlDataSource database)
{
    protected abstract string Insert { get; }
    protected abstract string Select { get; }

    public static OrderStore For(Version release, NpgsqlDataSource database) => release.Major switch
    {
        1 => new PhoneOnly(database),
        // TODO Lab 26 (3): while 2.0 rolls out, 1.0 is still working on the same database. And tomorrow you may have to go back to 1.0.
        // Which SQL gets along with the schema before AND after? You need a step in between, and Migrations/3.0.sql and 4.0.sql.
        _ => new ContactOnly(database)
    };

    public async Task Add(Guid id, string contact, CancellationToken ct)
    {
        await using var command = database.CreateCommand(Insert);
        command.Parameters.Add(new() { Value = id });
        command.Parameters.Add(new() { Value = contact });
        await command.ExecuteNonQueryAsync(ct);
    }

    public async Task<string?> Contact(Guid id, CancellationToken ct)
    {
        await using var command = database.CreateCommand(Select);
        command.Parameters.Add(new() { Value = id });
        return await command.ExecuteScalarAsync(ct) as string;
    }

    /// <summary>1.0</summary>
    private sealed class PhoneOnly(NpgsqlDataSource database) : OrderStore(database)
    {
        protected override string Insert => "INSERT INTO orders (id, phone) VALUES ($1, $2)";
        protected override string Select => "SELECT phone FROM orders WHERE id = $1";
    }

    /// <summary>2.0</summary>
    private sealed class ContactOnly(NpgsqlDataSource database) : OrderStore(database)
    {
        protected override string Insert => "INSERT INTO orders (id, contact) VALUES ($1, $2)";
        protected override string Select => "SELECT contact FROM orders WHERE id = $1";
    }
}
