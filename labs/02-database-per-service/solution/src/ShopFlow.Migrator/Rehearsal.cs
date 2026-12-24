using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using ShopFlow.Shop;
using ShopFlow.Shop.Migration;

namespace ShopFlow.Migrator;

/// <summary>Customers keep ordering through the real API while the migration runs. Prints what they noticed.</summary>
internal sealed class Rehearsal(Databases databases, Shop.Migration.Migrator migrator, string url)
{
    private sealed record Call(string Step, bool Write, int Status, double Milliseconds);

    private readonly ConcurrentQueue<Call> _calls = new();
    private volatile string _step = "OldOnly";
    private long _placed;

    public async Task<int> RunAsync(string breakMode, CancellationToken ct)
    {
        await databases.ResetAsync(ct: ct);
        var before = await new StockStore(databases.Old).TotalsAsync(ct);
        using var http = new HttpClient(new SocketsHttpHandler { MaxConnectionsPerServer = 64 }) { BaseAddress = new Uri(url), Timeout = TimeSpan.FromSeconds(10) };
        Console.WriteLine($"shop is in phase {await http.GetStringAsync("/health", ct)}");
        for (var i = 0; i < 200; i++) await CustomerAsync(http, record: false);   // JIT and pools

        using var closing = new CancellationTokenSource();
        var customers = Enumerable.Range(0, 16).Select(_ => Task.Run(async () =>
        {
            while (!closing.IsCancellationRequested) { await CustomerAsync(http, record: true); await Task.Delay(10); }
        })).ToArray();

        await Task.Delay(3000, ct);
        await SwitchAsync(Phase.DualWrite);
        if (breakMode == "read-early")
        {
            Console.WriteLine("  BREAK: switching the reads before the backfill (--force)");
            await SwitchAsync(Phase.ReadNew, force: true);
            await Task.Delay(3000, ct);
            Console.WriteLine($"  going back to DualWrite");
            await SwitchAsync(Phase.DualWrite);
        }

        var early = await migrator.SwitchAsync(Phase.ReadNew, force: false, ct);
        Console.WriteLine($"  too early on purpose: {(early.Switched ? "SWITCHED (!)" : "refused, " + early.Refused)}");

        _step = "DualWrite + backfill";
        var b = await migrator.BackfillAsync(500, TimeSpan.FromMilliseconds(5), ct);
        Console.WriteLine($"  backfill: {b.Stock:N0} products, {b.Reservations:N0} reservations, {b.Batches} batches, {b.Elapsed.TotalSeconds:F1} s");
        _step = "DualWrite";
        var clock = Stopwatch.StartNew();
        var difference = await migrator.VerifyAsync(ct);
        Console.WriteLine($"  verify: {difference.Count} rows differ ({clock.Elapsed.TotalSeconds:F1} s, shop open)");

        await SwitchAsync(Phase.ReadNew);
        await Task.Delay(3000, ct);
        await SwitchAsync(Phase.NewPrimary);
        await Task.Delay(3000, ct);
        Console.WriteLine("  rollback drill:");
        await SwitchAsync(Phase.ReadNew);
        await Task.Delay(1000, ct);
        await SwitchAsync(Phase.NewPrimary);
        await Task.Delay(1000, ct);
        await SwitchAsync(Phase.NewOnly);
        await Task.Delay(3000, ct);
        closing.Cancel();
        await Task.WhenAll(customers);

        Console.WriteLine($"\n{"step",-22}{"writes",8}{"p50 ms",9}{"p99 ms",9}{"max ms",9}{"reads",8}{"p99 ms",9}{"404",7}{"errors",8}");
        foreach (var g in _calls.GroupBy(c => c.Step))
        {
            var (w, r) = (g.Where(c => c.Write).Select(c => c.Milliseconds).Order().ToArray(), g.Where(c => !c.Write).Select(c => c.Milliseconds).Order().ToArray());
            Console.WriteLine($"{g.Key,-22}{w.Length,8}{P(w, .5),9:F1}{P(w, .99),9:F1}{P(w, 1),9:F1}{r.Length,8}{P(r, .99),9:F1}{g.Count(c => c.Status == 404),7}{g.Count(c => c.Status is 0 or >= 500),8}");
        }

        var after = await new StockStore(databases.New).TotalsAsync(ct);
        await using var count = databases.Old.CreateCommand("SELECT count(*) FROM ordering.orders");
        var orders = (long)(await count.ExecuteScalarAsync(ct))!;
        var lost = before.Reservations + _placed - after.Reservations;
        Console.WriteLine($"\norders accepted {_placed:N0}, reservations missing in the new database {lost}, orders table {orders - before.Reservations - _placed:+0;-0;0}, invariant {(after.InvariantHolds ? "ok" : "BROKEN")}");
        Console.WriteLine($"customers saw {_calls.Count(c => c.Status is 0 or >= 500)} errors and {_calls.Count(c => c.Status == 404)} \"product not found\"");
        return lost <= 0 && after.InvariantHolds ? 0 : 1;

        async Task SwitchAsync(Phase to, bool force = false)
        {
            var result = await migrator.SwitchAsync(to, force, ct);
            _step = result.Switched ? to.ToString() : _step;
            Console.WriteLine(result.Switched
                ? $"{result.From} -> {to}: writes held back {result.WritesHeldBack.TotalMilliseconds:F0} ms"
                : $"REFUSED {result.From} -> {to}: {result.Refused}");
            if (!result.Switched) throw new InvalidOperationException(result.Refused);
        }
    }

    /// <summary>Looks at a product, then orders it. Half of the orders go to 50 popular products.</summary>
    private async Task CustomerAsync(HttpClient http, bool record)
    {
        var sku = $"SKU-{(Random.Shared.Next(2) == 0 ? Random.Shared.Next(1, 51) : Random.Shared.Next(1, 20_001)):D6}";
        await TimeAsync(false, () => http.GetAsync($"/stock/{sku}"));
        await TimeAsync(true, () => http.PostAsJsonAsync("/orders", new PlaceOrder(Guid.NewGuid(), sku, 1)));

        async Task TimeAsync(bool write, Func<Task<HttpResponseMessage>> call)
        {
            var (step, start, status) = (_step, Stopwatch.GetTimestamp(), 0);
            try { using var response = await call(); status = (int)response.StatusCode; }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { }
            if (write && status == (int)HttpStatusCode.Created) Interlocked.Increment(ref _placed);
            if (record) _calls.Enqueue(new Call(step, write, status, Stopwatch.GetElapsedTime(start).TotalMilliseconds));
        }
    }

    private static double P(double[] sorted, double p) => sorted.Length == 0 ? 0 : sorted[Math.Min(sorted.Length - 1, (int)(p * sorted.Length))];
}
