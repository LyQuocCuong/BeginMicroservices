using Npgsql;

namespace ShopFlow.Shop;

public static class Database
{
    public static async Task CreateAsync(NpgsqlDataSource db)
    {
        // Several replicas start at the same moment. The lock lets one of them create the tables, the others wait and find them.
        await using var command = db.CreateCommand("""
            BEGIN;
            SELECT pg_advisory_xact_lock(4221);
            CREATE TABLE IF NOT EXISTS products (id int PRIMARY KEY, name text NOT NULL, price numeric(12,2) NOT NULL);
            INSERT INTO products SELECT n, 'Tea number ' || n, 5 + n % 40 FROM generate_series(1, 200) n ON CONFLICT DO NOTHING;
            CREATE TABLE IF NOT EXISTS cart_lines (id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY, visit uuid NOT NULL, product_id int NOT NULL);
            CREATE TABLE IF NOT EXISTS orders (
                id uuid PRIMARY KEY, product_id int NOT NULL, amount numeric(12,2) NOT NULL, status text NOT NULL,
                invoice_no bigint UNIQUE, created_at timestamptz NOT NULL DEFAULT now());
            -- The tax office wants invoice numbers without gaps. A sequence leaves a gap after every rollback, so this is one row with a counter.
            CREATE TABLE IF NOT EXISTS invoice_counter (one bool PRIMARY KEY DEFAULT true CHECK (one), last bigint NOT NULL);
            INSERT INTO invoice_counter (last) VALUES (0) ON CONFLICT DO NOTHING;
            COMMIT;
            """);
        await command.ExecuteNonQueryAsync();
    }
}
