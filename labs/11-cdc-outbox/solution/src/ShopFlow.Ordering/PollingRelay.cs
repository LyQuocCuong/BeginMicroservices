using System.Text;
using Confluent.Kafka;
using Npgsql;
using ShopFlow.Cdc;

namespace ShopFlow.Ordering;

/// <summary>The relay that CDC replaces: ask the table for new events, send them, mark them. Correct, but it never stops asking.</summary>
public sealed class PollingRelay(NpgsqlDataSource db, string kafka, string topic = Topics.Orders) : IDisposable
{
    private const int BatchSize = 500;
    private readonly IProducer<string, string> _producer = new ProducerBuilder<string, string>(Topics.Producer(kafka)).Build();

    /// <summary>Tests only: the process "dies" after Kafka has the events and before the table knows it.</summary>
    public bool DieBeforeMarking { get; set; }

    public async Task RunAsync(TimeSpan interval, CancellationToken ct)
    {
        try
        {
            while (true)
                if (await PublishOnceAsync(ct) < BatchSize) await Task.Delay(interval, ct);     // a full batch means there is more
        }
        catch (Exception) when (ct.IsCancellationRequested) { }
    }

    public async Task<int> PublishOnceAsync(CancellationToken ct = default)
    {
        await using var connection = await db.OpenConnectionAsync(ct);
        await using var tx = await connection.BeginTransactionAsync(ct);
        var (sending, seqs, oldest) = (new List<Task>(), new List<long>(), DateTime.MaxValue);

        // FOR UPDATE without SKIP LOCKED: a second relay waits, so the events of an order cannot overtake each other.
        await using (var select = new NpgsqlCommand("""
            SELECT seq, id, aggregateid, type, payload::text, occurred_at FROM ordering.outbox
            WHERE published_at IS NULL ORDER BY seq LIMIT 500 FOR UPDATE
            """, connection, tx))
        await using (var row = await select.ExecuteReaderAsync(ct))
        {
            while (await row.ReadAsync(ct))
            {
                var at = row.GetDateTime(5);
                sending.Add(_producer.ProduceAsync(topic, new Message<string, string>
                {
                    Key = row.GetString(2), Value = row.GetString(4), Timestamp = new Timestamp(DateTime.SpecifyKind(at, DateTimeKind.Utc)),
                    Headers = new Headers { { "id", Encoding.UTF8.GetBytes(row.GetGuid(1).ToString()) }, { "type", Encoding.UTF8.GetBytes(row.GetString(3)) } },
                }, ct));
                seqs.Add(row.GetInt64(0));
                if (at < oldest) oldest = at;
            }
        }
        if (seqs.Count == 0) return 0;

        await Task.WhenAll(sending);
        if (DieBeforeMarking) return seqs.Count;                                    // the transaction rolls back: they are sent again

        await using var update = new NpgsqlCommand("UPDATE ordering.outbox SET published_at = now() WHERE seq = ANY($1) AND occurred_at >= $2", connection, tx);
        update.Parameters.AddWithValue(seqs.ToArray());
        update.Parameters.AddWithValue(oldest);
        await update.ExecuteNonQueryAsync(ct);
        await tx.CommitAsync(ct);
        return seqs.Count;
    }

    public void Dispose() => _producer.Dispose();
}
