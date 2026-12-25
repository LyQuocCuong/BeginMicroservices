using System.Text.Json;
using Elastic.Clients.Elasticsearch;
using Elastic.Clients.Elasticsearch.IndexManagement;
using MongoDB.Bson.Serialization.Attributes;
using MongoDB.Driver;

namespace ShopFlow.ReadModels;

/// <param name="Missing">Orders that only the live generation has.</param>
/// <param name="Extra">Orders that only the other generation has.</param>
/// <param name="Different">Orders whose documents differ and stay different after a second look.</param>
public sealed record Comparison(long Checked, int Missing, int Extra, int Different, string? Example)
{
    public bool Same => Missing + Extra + Different == 0;
}

/// <summary>Knows which generation is live, compares two generations and swaps them. Both keep consuming, so going back is the same operation.</summary>
public sealed class ReadModelSwitch(ReadModelSet models)
{
    private sealed record Pointer([property: BsonId] string Name, string Generation, string? Previous, DateTime SwitchedAt);

    private const string PointerName = "order-history";
    private readonly IMongoCollection<Pointer> _pointers = models.Database.GetCollection<Pointer>("read_model_pointers");

    public async Task<string?> LiveAsync(CancellationToken ct = default) => (await _pointers.Find(p => p.Name == PointerName).FirstOrDefaultAsync(ct))?.Generation;

    /// <summary>The very first generation goes live at once: there is nothing to compare it with.</summary>
    public async Task GoLiveIfFirstAsync(string generation, CancellationToken ct = default)
    {
        if (await LiveAsync(ct) is not null) return;
        await SwapAsync(null, generation, ct);
    }

    /// <summary>
    /// Reads both collections in the order of their id and merges them. Orders move on while we read, so every suspect gets a second look:
    /// two documents with the same version must have the same content; a document that is behind must catch up.
    /// </summary>
    public async Task<Comparison> CompareAsync(string from, string to, TimeSpan? patience = null, CancellationToken ct = default)
    {
        var (left, right) = (models.Store(from).Orders, models.Store(to).Orders);
        List<string> suspects = [];
        long count = 0;
        await using (var a = ReadAll(left, ct).GetAsyncEnumerator(ct))
        await using (var b = ReadAll(right, ct).GetAsyncEnumerator(ct))
        {
            var (hasA, hasB) = (await a.MoveNextAsync(), await b.MoveNextAsync());
            for (; hasA || hasB; count++)
            {
                var order = !hasA ? 1 : !hasB ? -1 : string.CompareOrdinal(a.Current.OrderId, b.Current.OrderId);
                if (order != 0 || Content(a.Current) != Content(b.Current)) suspects.Add(order <= 0 ? a.Current.OrderId : b.Current.OrderId);
                if (order <= 0) hasA = await a.MoveNextAsync();
                if (order >= 0) hasB = await b.MoveNextAsync();
            }
        }

        var until = DateTime.UtcNow + (patience ?? TimeSpan.FromSeconds(5));
        while (true)
        {
            var (missing, extra, different) = (0, 0, 0);
            List<string> still = [];
            foreach (var chunk in suspects.Chunk(500))
            {
                var inLeft = (await left.Find(o => chunk.Contains(o.OrderId)).ToListAsync(ct)).ToDictionary(o => o.OrderId);
                var inRight = (await right.Find(o => chunk.Contains(o.OrderId)).ToListAsync(ct)).ToDictionary(o => o.OrderId);
                foreach (var id in chunk)
                {
                    var (l, r) = (inLeft.GetValueOrDefault(id), inRight.GetValueOrDefault(id));
                    if (l is not null && r is not null && Content(l) == Content(r)) continue;
                    still.Add(id);
                    if (r is null) missing++; else if (l is null) extra++; else different++;
                }
            }
            if (still.Count == 0 || DateTime.UtcNow >= until) return new Comparison(count, missing, extra, different, still.FirstOrDefault());
            suspects = still;
            await Task.Delay(100, ct);
        }
    }

    /// <summary>Makes <paramref name="to"/> live. Refuses when the two generations differ, unless forced.</summary>
    public Task<Comparison> SwitchAsync(string to, bool force = false, TimeSpan? patience = null, CancellationToken ct = default)
    {
        // TODO Lab 12 (6): find the live generation, compare it with the new one (CompareAsync), and swap only when they are the same or
        // when forced. Return the comparison in both cases.
        throw new NotImplementedException("TODO Lab 12 (6)");
    }

    private async Task SwapAsync(string? from, string to, CancellationToken ct)
    {
        // TODO Lab 12 (6): this only ADDS the alias. When there was a generation before, its index must lose the alias IN THE SAME request:
        // otherwise a search finds every order twice, or nothing for a moment.
        List<IndexUpdateAliasesAction> actions = [new() { Add = new AddAction { Index = models.Index(to).Name, Alias = models.Options.Alias } }];
        var response = await models.Elastic.Indices.UpdateAliasesAsync(new UpdateAliasesRequest { Actions = actions }, ct);
        if (!response.IsValidResponse) throw new InvalidOperationException($"Alias not changed: {response.DebugInformation}");

        await _pointers.ReplaceOneAsync(p => p.Name == PointerName, new Pointer(PointerName, to, from, DateTime.UtcNow), new ReplaceOptions { IsUpsert = true }, ct);
    }

    /// <summary>The revision counts writes, not facts: it may differ.</summary>
    private static string Content(OrderView view) => JsonSerializer.Serialize(view with { Revision = 0 });

    private static async IAsyncEnumerable<OrderView> ReadAll(IMongoCollection<OrderView> orders, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        using var cursor = await orders.Find(Builders<OrderView>.Filter.Empty).SortBy(o => o.OrderId).ToCursorAsync(ct);
        while (await cursor.MoveNextAsync(ct))
            foreach (var view in cursor.Current) yield return view;
    }
}
