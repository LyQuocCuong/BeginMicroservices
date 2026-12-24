using Microsoft.Data.Sqlite;

namespace ShopFlow.SharedDb;

public sealed record ServiceHealth(string Service, bool Works, string Detail);

/// <summary>Four services, and the query each of them runs at every request.</summary>
public abstract class Landscape : IDisposable
{
    private readonly List<SqliteConnection> _connections = [];

    protected SqliteConnection NewDatabase(string schema)
    {
        var db = new SqliteConnection("Data Source=:memory:");
        db.Open();
        _connections.Add(db);
        Execute(db, schema);
        return db;
    }

    protected static void Execute(SqliteConnection db, string sql)
    {
        using var command = db.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    /// <summary>The Catalog team renames products.price to list_price and deploys Catalog. Nobody else deploys.</summary>
    public abstract void CatalogTeamRenamesPriceColumn();

    protected abstract IEnumerable<(string Service, SqliteConnection Db, string Query)> Services { get; }

    public IReadOnlyList<ServiceHealth> CallEveryService() => [.. Services.Select(s =>
    {
        try
        {
            using var command = s.Db.CreateCommand();
            command.CommandText = s.Query;
            return new ServiceHealth(s.Service, true, $"ok ({command.ExecuteScalar()})");
        }
        catch (SqliteException ex)
        {
            return new ServiceHealth(s.Service, false, ex.Message);
        }
    })];

    public void Dispose()
    {
        foreach (var connection in _connections) connection.Dispose();
        GC.SuppressFinalize(this);
    }
}

/// <summary>The distributed monolith: four processes, four pipelines, ONE schema that everybody reads.</summary>
public sealed class SharedDatabase : Landscape
{
    private readonly SqliteConnection _db;
    private string _catalogColumn = "price";

    public SharedDatabase() => _db = NewDatabase("""
        CREATE TABLE products (sku TEXT PRIMARY KEY, price REAL, on_hand INTEGER);
        INSERT INTO products VALUES ('PHONE', 20000000, 10);
        """);

    public override void CatalogTeamRenamesPriceColumn()
    {
        Execute(_db, "ALTER TABLE products RENAME COLUMN price TO list_price");
        _catalogColumn = "list_price";
    }

    protected override IEnumerable<(string, SqliteConnection, string)> Services =>
    [
        ("Catalog", _db, $"SELECT {_catalogColumn} FROM products WHERE sku = 'PHONE'"),
        ("Checkout", _db, "SELECT price * 2 FROM products WHERE sku = 'PHONE'"),
        ("Inventory", _db, "SELECT SUM(on_hand * price) FROM products"),
        ("Reporting", _db, "SELECT AVG(price) FROM products"),
    ];
}

/// <summary>Each service owns its data. What the others need from Catalog arrives through a contract they keep a copy of.</summary>
public sealed class DatabasePerService : Landscape
{
    private readonly SqliteConnection _catalog, _checkout, _inventory, _reporting;
    private string _catalogColumn = "price";

    public DatabasePerService()
    {
        const string copy = "CREATE TABLE known_prices (sku TEXT PRIMARY KEY, price REAL); INSERT INTO known_prices VALUES ('PHONE', 20000000);";
        _catalog = NewDatabase("CREATE TABLE products (sku TEXT PRIMARY KEY, price REAL); INSERT INTO products VALUES ('PHONE', 20000000);");
        _checkout = NewDatabase(copy);
        _inventory = NewDatabase(copy + "CREATE TABLE stock (sku TEXT PRIMARY KEY, on_hand INTEGER); INSERT INTO stock VALUES ('PHONE', 10);");
        _reporting = NewDatabase(copy);
    }

    public override void CatalogTeamRenamesPriceColumn()
    {
        Execute(_catalog, "ALTER TABLE products RENAME COLUMN price TO list_price");
        _catalogColumn = "list_price";
    }

    protected override IEnumerable<(string, SqliteConnection, string)> Services =>
    [
        ("Catalog", _catalog, $"SELECT {_catalogColumn} FROM products WHERE sku = 'PHONE'"),
        // TODO Lab 00 (4): these three still read Catalog's private table. Point each one at its OWN database
        // (_checkout, _inventory, _reporting) and its own copy of the prices (known_prices, see the constructor).
        ("Checkout", _catalog, "SELECT price * 2 FROM products WHERE sku = 'PHONE'"),
        ("Inventory", _catalog, "SELECT COUNT(*) * price FROM products"),
        ("Reporting", _catalog, "SELECT AVG(price) FROM products"),
    ];
}
