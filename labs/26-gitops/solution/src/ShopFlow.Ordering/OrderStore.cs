using Npgsql;

namespace ShopFlow.Ordering;

/// <summary>
/// The column "phone" becomes "contact", because customers may now leave an e-mail address instead.
/// During a release two versions work on one database, and after a rollback the old one works on the new schema.
/// So every release must get along with the schema of the release before AND after it.
/// </summary>
public abstract class OrderStore(NpgsqlDataSource database)
{
    protected abstract string Insert { get; }
    protected abstract string Select { get; }

    public static OrderStore For(Version release, NpgsqlDataSource database) => release.Major switch
    {
        1 => new PhoneOnly(database),
        2 => new PhoneAndContact(database),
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

    /// <summary>2.0: writes both, so that 1.0 can read its orders. Reads both, because 1.0 is still writing.</summary>
    private sealed class PhoneAndContact(NpgsqlDataSource database) : OrderStore(database)
    {
        protected override string Insert => "INSERT INTO orders (id, phone, contact) VALUES ($1, $2, $2)";
        protected override string Select => "SELECT COALESCE(contact, phone) FROM orders WHERE id = $1";
    }

    /// <summary>3.0 and later: "phone" is not mentioned any more, so 4.0 may drop it.</summary>
    private sealed class ContactOnly(NpgsqlDataSource database) : OrderStore(database)
    {
        protected override string Insert => "INSERT INTO orders (id, contact) VALUES ($1, $2)";
        protected override string Select => "SELECT contact FROM orders WHERE id = $1";
    }
}
