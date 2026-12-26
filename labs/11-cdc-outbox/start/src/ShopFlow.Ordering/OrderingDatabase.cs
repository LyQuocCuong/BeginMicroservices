using Npgsql;

namespace ShopFlow.Ordering;

public static class OrderingDatabase
{
    /// <summary>
    /// Tables, plus what the database administrator prepares for CDC: a login that may read ONE table, and a publication.
    /// Debezium can create the publication itself, but then its login has to own the table.
    /// </summary>
    public static async Task CreateAsync(NpgsqlDataSource db, string cdcPassword = "cdc-demo", CancellationToken ct = default)
    {
        await using var command = db.CreateCommand($"""
            SELECT pg_advisory_xact_lock(4111);
            CREATE SCHEMA IF NOT EXISTS ordering;
            CREATE TABLE IF NOT EXISTS ordering.orders (
                id text PRIMARY KEY, customer text NOT NULL, country text NOT NULL, total_amount numeric(12,0) NOT NULL,
                status text NOT NULL, version int NOT NULL, placed_at timestamptz NOT NULL);

            -- Column names are the defaults of the Outbox Event Router. One partition per day: cleaning up is DROP, not DELETE.
            -- occurred_at has no time zone (always UTC): the router needs a number, and Debezium turns timestamptz into text.
            CREATE TABLE IF NOT EXISTS ordering.outbox (
                seq bigint GENERATED ALWAYS AS IDENTITY, id uuid NOT NULL, aggregatetype text NOT NULL, aggregateid text NOT NULL,
                type text NOT NULL, payload jsonb NOT NULL, occurred_at timestamp NOT NULL,
                published_at timestamptz,                       -- only the polling relay writes this
                PRIMARY KEY (seq, occurred_at)) PARTITION BY RANGE (occurred_at);
            CREATE INDEX IF NOT EXISTS outbox_unpublished ON ordering.outbox (seq) WHERE published_at IS NULL;

            DO $$ BEGIN     -- a login belongs to the whole server, so another database may have made it already
              CREATE ROLE cdc LOGIN REPLICATION PASSWORD '{cdcPassword}';
            EXCEPTION WHEN duplicate_object OR unique_violation THEN NULL;
            END $$;
            DO $$ BEGIN
              IF NOT EXISTS (SELECT FROM pg_publication WHERE pubname = 'outbox_pub') THEN
                -- insert only: marking or deleting a row is housekeeping, not an event. Via the root: partitions stay invisible.
                CREATE PUBLICATION outbox_pub FOR TABLE ordering.outbox WITH (publish = 'insert', publish_via_partition_root = true);
              END IF;
            END $$;
            GRANT USAGE ON SCHEMA ordering TO cdc;
            GRANT SELECT ON ordering.outbox TO cdc;
            """);
        await command.ExecuteNonQueryAsync(ct);
        await new OutboxPartitions(db).CreateAsync(DateOnly.FromDateTime(DateTime.UtcNow), days: 7, ct);
    }
}
