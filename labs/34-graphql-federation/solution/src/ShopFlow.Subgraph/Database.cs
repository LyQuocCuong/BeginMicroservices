using Npgsql;

namespace ShopFlow.Subgraph;

/// <summary>A small layer over Npgsql that counts statements. That number is how you see an N+1.</summary>
public sealed class Database(NpgsqlDataSource source)
{
    private long _statements;

    public long Statements => Interlocked.Read(ref _statements);

    public async Task<List<T>> QueryAsync<T>(string sql, Func<NpgsqlDataReader, T> map, CancellationToken ct, params object[] args)
    {
        Interlocked.Increment(ref _statements);
        await using var command = source.CreateCommand(sql);
        foreach (var arg in args) command.Parameters.Add(new NpgsqlParameter { Value = arg });
        await using var reader = await command.ExecuteReaderAsync(ct);
        var rows = new List<T>();
        while (await reader.ReadAsync(ct)) rows.Add(map(reader));
        return rows;
    }
}
