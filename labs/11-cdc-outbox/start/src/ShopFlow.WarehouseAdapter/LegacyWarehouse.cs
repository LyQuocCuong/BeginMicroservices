using Npgsql;

namespace ShopFlow.WarehouseAdapter;

/// <summary>Plays the program from 2009: its own database, short column names, one-letter codes, local time without a zone.</summary>
public sealed class LegacyWarehouse(NpgsqlDataSource db)
{
    /// <summary>The table is theirs. The last three lines are ours, and they are all we may change: rights and a publication, no code.</summary>
    public async Task CreateAsync(CancellationToken ct = default) => await RunAsync("""
        SELECT pg_advisory_xact_lock(4112);
        CREATE TABLE IF NOT EXISTS shp_dlv (dlv_no int PRIMARY KEY, ord_ref text NOT NULL, carr_cd text NOT NULL, stat_cd char(1) NOT NULL, upd_ts timestamp NOT NULL);
        GRANT SELECT ON shp_dlv TO cdc;
        DO $$ BEGIN
          IF NOT EXISTS (SELECT FROM pg_publication WHERE pubname = 'warehouse_pub') THEN CREATE PUBLICATION warehouse_pub FOR TABLE shp_dlv; END IF;
        END $$;
        """, [], ct);

    public Task AddAsync(int delivery, string orderId, string carrier, CancellationToken ct = default) => RunAsync(
        "INSERT INTO shp_dlv VALUES ($1, $2, $3, 'N', now() AT TIME ZONE 'Asia/Ho_Chi_Minh')", [delivery, orderId, carrier], ct);

    public Task SetStatusAsync(int delivery, char status, CancellationToken ct = default) => RunAsync(
        "UPDATE shp_dlv SET stat_cd = $2, upd_ts = now() AT TIME ZONE 'Asia/Ho_Chi_Minh' WHERE dlv_no = $1", [delivery, status.ToString()], ct);

    private async Task RunAsync(string sql, object[] values, CancellationToken ct)
    {
        await using var command = db.CreateCommand(sql);
        foreach (var value in values) command.Parameters.AddWithValue(value);
        await command.ExecuteNonQueryAsync(ct);
    }
}
