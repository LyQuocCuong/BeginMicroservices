using Npgsql;

namespace ShopFlow.Inventory;

/// <summary>Who wants this, and why. Nobody changes data of customers without both.</summary>
public record Approval(string? Ticket, string? ApprovedBy)
{
    public string? Problem => string.IsNullOrWhiteSpace(Ticket) || string.IsNullOrWhiteSpace(ApprovedBy) ? "A correction needs a ticket, and a person who has approved it." : null;
}

/// <summary>Reserve what an order needs, because its event has been lost for good.</summary>
public sealed record Correction(Guid Id, string Product, int Quantity, DateTimeOffset OrderedAt, string? Ticket, string? ApprovedBy) : Approval(Ticket, ApprovedBy);

public sealed partial class Stock
{
    /// <summary>The change and the line in the list of corrections are one transaction. Twice the same correction changes nothing the second time.</summary>
    public async Task<bool> CorrectAsync(Correction correction)
    {
        await using var connection = await db.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();

        // The lock on the product keeps "before" true until the end.
        await using var look = new NpgsqlCommand("SELECT on_hand FROM products WHERE id = $1 AND NOT EXISTS (SELECT FROM reservations WHERE order_id = $2) FOR UPDATE", connection).With(correction.Product, correction.Id);
        if (await look.ExecuteScalarAsync() is not long before) return false;
        if (await ReserveAsync(connection, [new(correction.Id, correction.Product, correction.Quantity, correction.OrderedAt)]) == 0) return false;
        await WriteDownAsync(connection, correction, "reserve", $"order {correction.Id}", $"{correction.Product}: {before}", $"{correction.Product}: {before - correction.Quantity}");
        await transaction.CommitAsync();
        return true;
    }

    /// <summary>Kafka has deleted events that we have not read. Go on behind the hole, and leave a note how big it is.</summary>
    public async Task<long> SkipAsync(IReadOnlyDictionary<int, long> firstAvailable, Approval approval)
    {
        await using var connection = await db.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        var skipped = 0L;
        foreach (var (partition, first) in firstAvailable)
        {
            await using var look = new NpgsqlCommand("SELECT next_offset FROM positions WHERE partition = $1 FOR UPDATE", connection).With(partition);
            if (await look.ExecuteScalarAsync() is not long next || next >= first) continue;
            await using var move = new NpgsqlCommand("UPDATE positions SET next_offset = $2 WHERE partition = $1", connection).With(partition, first);
            await move.ExecuteNonQueryAsync();
            await WriteDownAsync(connection, approval, "skip", $"partition {partition}", $"{next}", $"{first}");
            skipped += first - next;
        }
        await transaction.CommitAsync();
        return skipped;
    }

    private static async Task WriteDownAsync(NpgsqlConnection connection, Approval approval, string what, string subject, string before, string after)
    {
        await using var insert = new NpgsqlCommand("INSERT INTO corrections (ticket, approved_by, what, subject, before, after) VALUES ($1, $2, $3, $4, $5, $6)", connection).With(approval.Ticket!, approval.ApprovedBy!, what, subject, before, after);
        await insert.ExecuteNonQueryAsync();
    }
}
