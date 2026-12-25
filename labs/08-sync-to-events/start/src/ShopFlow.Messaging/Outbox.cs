using Microsoft.Extensions.Logging;
using Npgsql;
using Wolverine;
using Wolverine.RDBMS;   // DatabaseEnvelopeTransaction, IMessageDatabase
using Wolverine.Runtime;

namespace ShopFlow.Messaging;

/// <summary>
/// One database transaction for the business rows AND the outgoing events. BeginDDD Lab 28 wrote the outbox table and its
/// relay by hand; here Wolverine owns both (wolverine_outgoing_envelopes and its durability agent).
/// </summary>
public sealed class Outbox(IWolverineRuntime runtime, NpgsqlDataSource db, ILogger<Outbox> log)
{
    /// <summary>Tests only: the process "dies" right after the commit, before anything was sent.</summary>
    public bool DieAfterCommit { get; set; }

    public async Task CommitAsync(Func<NpgsqlTransaction, IMessageBus, Task> work, CancellationToken ct = default)
    {
        await using var connection = await db.OpenConnectionAsync(ct);
        await using var tx = await connection.BeginTransactionAsync(ct);

        // TODO Lab 08 (2): this bus knows nothing about tx, so PublishAsync sends at once - even when the commit fails later.
        //   Enlist the bus in the outbox: EnlistInOutbox takes a DatabaseEnvelopeTransaction, which takes the message
        //   database (runtime.Storage) and the transaction. From then on PublishAsync only INSERTs the event through tx, and
        //   somebody has to flush it after the commit. Think about who waits when the broker does not answer: start the flush
        //   without awaiting it, and log when it fails (Wolverine's durability agent will find the stored event).
        var bus = new MessageContext(runtime);

        await work(tx, bus);
        await tx.CommitAsync(ct);
        if (DieAfterCommit) return;

        _ = log;   // TODO Lab 08 (2): flush here
    }
}
