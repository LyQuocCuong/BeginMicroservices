using System.Diagnostics;

namespace ShopFlow.Shop.Migration;

public sealed record BackfillResult(long Stock, long Reservations, int Batches, TimeSpan Elapsed);

/// <summary>Differences between the primary and the copy, after giving rows in flight a second chance.</summary>
public sealed record Difference(IReadOnlyList<string> Stock, IReadOnlyList<Guid> Reservations)
{
    public int Count => Stock.Count + Reservations.Count;
}

public sealed record SwitchResult(Phase From, Phase To, bool Switched, TimeSpan WritesHeldBack, string? Refused = null);

/// <summary>The work of moving Inventory's tables, one restartable step at a time, while the shop stays open.</summary>
public sealed class Migrator(PhaseGate gate, StockStore old, StockStore @new)
{
    public static Migrator Create(Databases databases) =>
        new(new PhaseGate(databases.Gate), new StockStore(databases.Old), new StockStore(databases.New));

    public Task<Phase> PhaseAsync(CancellationToken ct) => gate.PeekAsync(ct);

    /// <summary>
    /// Copies the rows that existed before the dual write started. Small batches, each in its own transaction: no long
    /// locks, and after a crash it can simply run again, because applying a row twice changes nothing.
    /// </summary>
    public async Task<BackfillResult> BackfillAsync(int batchSize, TimeSpan pause, CancellationToken ct, Func<Task>? betweenReadAndWrite = null)
    {
        var clock = Stopwatch.StartNew();
        long stock = 0, reservations = 0;
        var batches = 0;

        for (var after = ""; ;)
        {
            var page = await old.StockPageAsync(after, batchSize, ct);
            if (page.Count == 0) break;
            if (betweenReadAndWrite is not null) await betweenReadAndWrite();
            await @new.ApplyAsync(page, [], ct);
            (after, stock, batches) = (page[^1].Sku, stock + page.Count, batches + 1);
            await Task.Delay(pause, ct);
        }

        for (var (order, sku) = (Guid.Empty, ""); ;)
        {
            var page = await old.ReservationPageAsync(order, sku, batchSize, ct);
            if (page.Count == 0) break;
            await @new.ApplyAsync([], page, ct);
            (order, sku, reservations, batches) = (page[^1].OrderId, page[^1].Sku, reservations + page.Count, batches + 1);
            await Task.Delay(pause, ct);
        }
        return new BackfillResult(stock, reservations, batches, clock.Elapsed);
    }

    /// <summary>
    /// Compares every row. Under load the two reads happen at different moments, so a difference is only a SUSPECT:
    /// suspects are read again a moment later, and only those that still differ are reported.
    /// </summary>
    public async Task<Difference> VerifyAsync(CancellationToken ct)
    {
        var stock = await SuspectsAsync(old.StockPageAsync, @new.StockPageAsync, "", s => s.Sku, ct);
        var reservations = await SuspectsAsync(
            (after, size, c) => old.ReservationPageAsync(after.OrderId, after.Sku, size, c),
            (after, size, c) => @new.ReservationPageAsync(after.OrderId, after.Sku, size, c),
            new ReservationKey(Guid.Empty, ""), r => new ReservationKey(r.OrderId, r.Sku), ct);

        for (var attempt = 0; attempt < 5 && (stock.Count > 0 || reservations.Count > 0); attempt++)
        {
            await Task.Delay(100, ct);
            stock = await StillDifferentAsync(stock, old.GetManyAsync, @new.GetManyAsync, s => s.Sku, ct);
            reservations = await StillDifferentAsync(reservations, (keys, c) => old.GetReservationsAsync([.. keys.Select(k => k.OrderId)], c),
                (keys, c) => @new.GetReservationsAsync([.. keys.Select(k => k.OrderId)], c), r => new ReservationKey(r.OrderId, r.Sku), ct);
        }
        return new Difference([.. stock], [.. reservations.Select(r => r.OrderId)]);
    }

    /// <summary>Copies the differing rows again, from the current primary to the copy.</summary>
    public async Task<Difference> RepairAsync(Difference difference, CancellationToken ct)
    {
        var (from, to) = await gate.PeekAsync(ct) >= Phase.NewPrimary ? (@new, old) : (old, @new);
        foreach (var chunk in difference.Stock.Chunk(1000)) await to.ApplyAsync(await from.GetManyAsync(chunk, ct), [], ct);
        foreach (var chunk in difference.Reservations.Chunk(1000)) await to.ApplyAsync([], await from.GetReservationsAsync(chunk, ct), ct);
        return await VerifyAsync(ct);
    }

    /// <summary>
    /// One step forward or back. Moving reads or the primary is refused while the databases differ. The expensive,
    /// row-by-row check runs while the shop is open; only a cheap comparison of totals runs while writes are held back.
    /// </summary>
    public async Task<SwitchResult> SwitchAsync(Phase to, bool force, CancellationToken ct)
    {
        var from = await gate.PeekAsync(ct);
        SwitchResult Refuse(string why, TimeSpan held = default) => new(from, to, false, held, why);

        if (from == Phase.NewOnly) return Refuse("NewOnly is the point of no return: the old tables are out of date");
        if (Math.Abs(to - from) != 1) return Refuse("one step at a time");

        // Who becomes readable or primary must already have everything.
        var mustAgree = !force && (from, to) is (Phase.DualWrite, Phase.ReadNew) or (Phase.ReadNew, Phase.NewPrimary) or (Phase.NewPrimary, Phase.ReadNew);
        if (mustAgree && !force && await VerifyAsync(ct) is { Count: > 0 } difference)
            return Refuse($"{difference.Count} rows differ; run backfill or repair first");

        // The clock starts when we ASK for the lock: from then on new writes queue behind us.
        var held = Stopwatch.StartNew();
        await using var pass = await gate.EnterExclusiveAsync(ct);
        if (pass.Phase != from) return Refuse($"somebody else switched to {pass.Phase}", held.Elapsed);
        if (mustAgree && !force && await old.TotalsAsync(ct) != await @new.TotalsAsync(ct))
            return Refuse("totals differ although every write has finished", held.Elapsed);

        await pass.ChangeToAsync(to, ct);
        return new SwitchResult(from, to, true, held.Elapsed);
    }

    private sealed record ReservationKey(Guid OrderId, string Sku);

    private delegate Task<IReadOnlyList<TRow>> Page<TRow, in TKey>(TKey after, int size, CancellationToken ct);

    private static async Task<IReadOnlyList<TKey>> SuspectsAsync<TRow, TKey>(
        Page<TRow, TKey> left, Page<TRow, TKey> right, TKey start, Func<TRow, TKey> key, CancellationToken ct) where TKey : notnull
    {
        const int size = 5000;
        var a = ReadAsync(left);
        var b = ReadAsync(right);
        await Task.WhenAll(a, b);
        return Differences(a.Result, b.Result);

        async Task<Dictionary<TKey, TRow>> ReadAsync(Page<TRow, TKey> page)
        {
            var rows = new Dictionary<TKey, TRow>();   // fine for a lab; a billion rows would be hashed per key range in SQL
            for (var after = start; ;)
            {
                var chunk = await page(after, size, ct);
                if (chunk.Count == 0) return rows;
                foreach (var row in chunk) rows[key(row)] = row;
                after = key(chunk[^1]);
            }
        }
    }

    private static async Task<IReadOnlyList<TKey>> StillDifferentAsync<TRow, TKey>(IReadOnlyList<TKey> suspects,
        Func<TKey[], CancellationToken, Task<IReadOnlyList<TRow>>> left, Func<TKey[], CancellationToken, Task<IReadOnlyList<TRow>>> right,
        Func<TRow, TKey> key, CancellationToken ct) where TKey : notnull
    {
        var result = new List<TKey>();
        foreach (var chunk in suspects.Chunk(5000))
        {
            var a = left(chunk, ct);
            var b = right(chunk, ct);
            await Task.WhenAll(a, b);
            result.AddRange(Differences(a.Result.ToDictionary(key), b.Result.ToDictionary(key)));
        }
        return result;
    }

    private static List<TKey> Differences<TRow, TKey>(Dictionary<TKey, TRow> a, Dictionary<TKey, TRow> b) where TKey : notnull =>
        [.. a.Where(x => !b.TryGetValue(x.Key, out var other) || !x.Value!.Equals(other)).Select(x => x.Key), .. b.Keys.Where(k => !a.ContainsKey(k))];
}
