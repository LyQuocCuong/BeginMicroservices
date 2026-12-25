using Microsoft.Extensions.Logging;
using Npgsql;
using Wolverine;
using Wolverine.RDBMS;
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

        // From here on PublishAsync does not send: it INSERTs the event through this transaction.
        var bus = new MessageContext(runtime);
        bus.EnlistInOutbox(new DatabaseEnvelopeTransaction((IMessageDatabase)runtime.Storage, tx));

        await work(tx, bus);
        await tx.CommitAsync(ct);
        if (DieAfterCommit) return;

        // Deliberately not awaited: flushing waits for the first send, so a broker that HANGS would hang the checkout.
        // Nothing can get lost any more; what is not sent now, Wolverine's durability agent finds in the table.
        _ = SendAsync(bus);
    }

    private async Task SendAsync(MessageContext bus)
    {
        try { await bus.FlushOutgoingMessagesAsync(); }
        catch (Exception ex) { log.LogWarning(ex, "Events are stored but not sent yet"); }
    }
}
