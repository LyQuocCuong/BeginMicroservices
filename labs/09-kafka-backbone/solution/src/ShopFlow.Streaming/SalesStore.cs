using Microsoft.Data.Sqlite;

namespace ShopFlow.Streaming;

/// <param name="Events">Different events stored.</param>
/// <param name="Repeats">Events that arrived again and were ignored.</param>
/// <param name="OutOfOrder">Events that arrived after a later event of the same order.</param>
public sealed record SalesReport(long Events, long Repeats, long OutOfOrder, long Orders, IReadOnlyDictionary<string, long> RevenueByCountry);

/// <summary>
/// What the analytics team keeps: one SQLite file. The event id is the primary key, so an event that comes twice counts once.
/// Several processes may use the same file.
/// </summary>
public sealed class SalesStore
{
    private readonly string _connectionString;

    public SalesStore(string file)
    {
        if (Path.GetDirectoryName(Path.GetFullPath(file)) is { } folder) Directory.CreateDirectory(folder);
        _connectionString = new SqliteConnectionStringBuilder { DataSource = file, Pooling = false }.ConnectionString;
        using var connection = Open();
        Run(connection, """
            PRAGMA journal_mode = WAL;
            CREATE TABLE IF NOT EXISTS events (
                event_id TEXT PRIMARY KEY, order_id TEXT NOT NULL, type TEXT NOT NULL, country TEXT NOT NULL, amount INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS orders (order_id TEXT PRIMARY KEY, last_sequence INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS counters (name TEXT PRIMARY KEY, value INTEGER NOT NULL);
            INSERT OR IGNORE INTO counters VALUES ('repeats', 0), ('out-of-order', 0);
            """);
    }

    /// <summary>All of the batch or nothing: one transaction.</summary>
    public void Save(IReadOnlyCollection<OrderEvent> batch)
    {
        using var connection = Open();
        using var tx = connection.BeginTransaction();
        var (repeats, outOfOrder) = (0, 0);
        foreach (var e in batch)
        {
            if (Run(connection, "INSERT OR IGNORE INTO events VALUES ($1, $2, $3, $4, $5)",
                    e.EventId.ToString(), e.OrderId, e.Type.ToString(), e.Country, (long)e.Amount) == 0)
            {
                repeats++;
                continue;
            }
            // The state of an order only moves forward: an event that comes late is counted, not applied.
            if (Run(connection, """
                    INSERT INTO orders VALUES ($1, $2)
                    ON CONFLICT (order_id) DO UPDATE SET last_sequence = excluded.last_sequence WHERE excluded.last_sequence > last_sequence
                    """, e.OrderId, e.Sequence) == 0) outOfOrder++;
        }
        Run(connection, "UPDATE counters SET value = value + $1 WHERE name = 'repeats'", repeats);
        Run(connection, "UPDATE counters SET value = value + $1 WHERE name = 'out-of-order'", outOfOrder);
        tx.Commit();
    }

    public SalesReport Report()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT country, SUM(amount) FROM events WHERE type = 'OrderPaid' GROUP BY country ORDER BY 2 DESC";
        var revenue = new Dictionary<string, long>();
        using (var reader = command.ExecuteReader())
            while (reader.Read()) revenue[reader.GetString(0)] = reader.GetInt64(1);
        return new SalesReport(
            Number(connection, "SELECT COUNT(*) FROM events"),
            Number(connection, "SELECT value FROM counters WHERE name = 'repeats'"),
            Number(connection, "SELECT value FROM counters WHERE name = 'out-of-order'"),
            Number(connection, "SELECT COUNT(*) FROM orders"),
            revenue);
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        Run(connection, "PRAGMA synchronous = NORMAL");
        return connection;
    }

    private static int Run(SqliteConnection connection, string sql, params object[] values)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        for (var i = 0; i < values.Length; i++) command.Parameters.AddWithValue($"${i + 1}", values[i]);
        return command.ExecuteNonQuery();
    }

    private static long Number(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return (long)command.ExecuteScalar()!;
    }
}
