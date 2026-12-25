using Microsoft.Data.Sqlite;

namespace ShopFlow.Streaming;

/// <param name="Repeats">Events that came again and were ignored.</param>
/// <param name="Gaps">Events that were booked although an earlier event of the same order was still missing.</param>
/// <param name="Parked">Orders that wait until somebody repairs their first bad event.</param>
public sealed record LedgerReport(long Events, long Repeats, long Gaps, long Parked, IReadOnlyDictionary<string, long> PaidByCurrency);

/// <summary>What billing keeps: one SQLite file. The event id is the primary key, so an event that comes twice counts once.</summary>
public sealed class Ledger : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly HashSet<string> _currencies;
    private readonly Lock _lock = new();

    /// <param name="currencies">Billing refuses a currency it has no account for.</param>
    public Ledger(string file, params string[] currencies)
    {
        if (Path.GetDirectoryName(Path.GetFullPath(file)) is { } folder) Directory.CreateDirectory(folder);
        _currencies = [.. currencies.Length > 0 ? currencies : ["VND", "SGD"]];
        _connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = file, Pooling = false }.ConnectionString);
        _connection.Open();
        Run("""
            PRAGMA journal_mode = WAL;
            PRAGMA synchronous = NORMAL;
            CREATE TABLE IF NOT EXISTS events (
                event_id TEXT PRIMARY KEY, order_id TEXT NOT NULL, type TEXT NOT NULL, value INTEGER NOT NULL, currency TEXT NOT NULL, gap INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS orders (order_id TEXT PRIMARY KEY, last_sequence INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS parked (order_id TEXT PRIMARY KEY);
            CREATE TABLE IF NOT EXISTS counters (name TEXT PRIMARY KEY, value INTEGER NOT NULL);
            INSERT OR IGNORE INTO counters VALUES ('repeats', 0);
            """);
    }

    public void Book(OrderEvent e)
    {
        if (!_currencies.Contains(e.Amount.Currency)) throw new InvalidOperationException($"Billing has no account in {e.Amount.Currency}");
        lock (_lock)
        {
            using var tx = _connection.BeginTransaction();
            var last = Number("SELECT COALESCE((SELECT last_sequence FROM orders WHERE order_id = $1), 0)", e.OrderId);
            if (Run("INSERT OR IGNORE INTO events VALUES ($1, $2, $3, $4, $5, $6)",
                    e.EventId.ToString(), e.OrderId, e.Type.ToString(), e.Amount.Value, e.Amount.Currency, e.Sequence > last + 1 ? 1 : 0) == 0)
                Run("UPDATE counters SET value = value + 1 WHERE name = 'repeats'");
            else
                Run("""
                    INSERT INTO orders VALUES ($1, $2)
                    ON CONFLICT (order_id) DO UPDATE SET last_sequence = MAX(last_sequence, excluded.last_sequence)
                    """, e.OrderId, e.Sequence);
            tx.Commit();
        }
    }

    public bool IsParked(string orderId) { lock (_lock) return Number("SELECT COUNT(*) FROM parked WHERE order_id = $1", orderId) > 0; }
    public void Park(string orderId) { lock (_lock) Run("INSERT OR IGNORE INTO parked VALUES ($1)", orderId); }
    public void Release(string orderId) { lock (_lock) Run("DELETE FROM parked WHERE order_id = $1", orderId); }

    public LedgerReport Report()
    {
        lock (_lock)
        {
            using var command = _connection.CreateCommand();
            command.CommandText = "SELECT currency, SUM(value) FROM events WHERE type = 'OrderPaid' GROUP BY currency ORDER BY currency";
            var paid = new Dictionary<string, long>();
            using (var reader = command.ExecuteReader())
                while (reader.Read()) paid[reader.GetString(0)] = reader.GetInt64(1);
            return new LedgerReport(
                Number("SELECT COUNT(*) FROM events"), Number("SELECT value FROM counters WHERE name = 'repeats'"),
                Number("SELECT COUNT(*) FROM events WHERE gap = 1"), Number("SELECT COUNT(*) FROM parked"), paid);
        }
    }

    public void Dispose() => _connection.Dispose();

    private int Run(string sql, params object[] values)
    {
        using var command = Command(sql, values);
        return command.ExecuteNonQuery();
    }

    private long Number(string sql, params object[] values)
    {
        using var command = Command(sql, values);
        return (long)command.ExecuteScalar()!;
    }

    private SqliteCommand Command(string sql, object[] values)
    {
        var command = _connection.CreateCommand();
        command.CommandText = sql;
        for (var i = 0; i < values.Length; i++) command.Parameters.AddWithValue($"${i + 1}", values[i]);
        return command;
    }
}
