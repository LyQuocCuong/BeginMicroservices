using Microsoft.Extensions.Logging;
using Npgsql;
using Wolverine;
using Wolverine.RDBMS;
using Wolverine.Runtime;

namespace ShopFlow.Messaging;

public sealed class MessagingNotReadyException() : Exception("Messaging has not started yet");

/// <summary>One database transaction for the business rows AND the outgoing events (Lab 08). Never call another service inside.</summary>
public sealed class Outbox(IServiceProvider services, NpgsqlDataSource db, ILogger<Outbox> log)
{
    private readonly MessagingStartup _startup = (MessagingStartup)services.GetService(typeof(MessagingStartup))!;

    public async Task CommitAsync(Func<NpgsqlTransaction, IMessageBus, Task> work, CancellationToken ct = default)
    {
        if (!_startup.Ready) throw new MessagingNotReadyException();
        var runtime = (IWolverineRuntime)services.GetService(typeof(IWolverineRuntime))!;

        await using var connection = await db.OpenConnectionAsync(ct);
        await using var tx = await connection.BeginTransactionAsync(ct);

        // From here on PublishAsync does not send: it INSERTs the event through this transaction.
        var bus = new MessageContext(runtime);
        bus.EnlistInOutbox(new DatabaseEnvelopeTransaction((IMessageDatabase)runtime.Storage, tx));

        await work(tx, bus);
        await tx.CommitAsync(ct);

        // Deliberately not awaited: a broker that HANGS would hang the caller. Nothing can get lost any more; what is
        // not sent now, Wolverine's durability agent finds in the table.
        _ = SendAsync(bus);
    }

    private async Task SendAsync(MessageContext bus)
    {
        try { await bus.FlushOutgoingMessagesAsync(); }
        catch (Exception ex) { log.LogWarning(ex, "Events are stored but not sent yet"); }
    }
}
