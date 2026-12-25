using Npgsql;
using ShopFlow.Messaging;

namespace ShopFlow.Ordering;

public sealed record PriceSnapshot(DateTimeOffset AsOf, IReadOnlyList<Price> Prices);
public sealed record Quote(decimal Total, IReadOnlyList<OrderLine> Lines, DateTimeOffset AsOf);

/// <summary>
/// What Ordering does with a price it only has a copy of (agreed with Linh, PO):
/// up to 5 minutes old: use it. Older: ask Catalog. Catalog silent: sell at the copied price up to 60 minutes, then refuse.
/// </summary>
public static class PriceRule
{
    public static readonly TimeSpan FreshFor = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan UsableFor = TimeSpan.FromMinutes(60);

    /// <summary>Null: the product does not exist. Exception: nobody knows a price we may use.</summary>
    public static async Task<Price?> ChooseAsync(Price? copy, TimeSpan age, Func<Task<Price?>> askCatalog)
    {
        // TODO Lab 08 (3): the rule above in code. Fresh copy: no call. Otherwise ask Catalog and believe its answer, also
        // when it says null. If Catalog does not answer (HttpRequestException, TaskCanceledException), fall back to a copy
        // that is still usable, or let the exception through.
        await Task.CompletedTask;
        throw new NotImplementedException("TODO Lab 08 (3)");
    }
}

/// <summary>
/// Event-carried state transfer: the few columns of Catalog that a checkout needs, kept up to date by Catalog's events.
/// "How old is the copy" is a property of the FEED, not of a row: a price that never changes sends no event.
/// </summary>
public sealed class PriceCopy(NpgsqlDataSource db)
{
    public const string Tables = """
        CREATE TABLE IF NOT EXISTS price_copy (sku text PRIMARY KEY, amount numeric NOT NULL, version bigint NOT NULL);
        CREATE TABLE IF NOT EXISTS price_feed (id int PRIMARY KEY CHECK (id = 1), as_of timestamptz NOT NULL);
        """;

    // TODO Lab 08 (4): messages can overtake each other. Here the last one to ARRIVE wins, so an old price can replace a new
    // one. Let only a higher version win (you did the same for the stock rows in Lab 02).
    public Task ApplyAsync(Price price) => db.ExecuteAsync("""
        INSERT INTO price_copy AS mine (sku, amount, version) VALUES ($1, $2, $3)
        ON CONFLICT (sku) DO UPDATE SET amount = excluded.amount, version = excluded.version
        """, price.Sku, price.Amount, price.Version);

    public Task HeardAsync(DateTimeOffset asOf) => db.ExecuteAsync("""
        INSERT INTO price_feed (id, as_of) VALUES (1, $1)
        ON CONFLICT (id) DO UPDATE SET as_of = greatest(price_feed.as_of, excluded.as_of)
        """, asOf.ToUniversalTime());

    public async Task<(IReadOnlyDictionary<string, Price> Prices, DateTimeOffset AsOf)> ReadAsync(string[] skus, CancellationToken ct)
    {
        await using var select = db.CreateCommand("""
            SELECT p.sku, p.amount, p.version, f.as_of FROM price_feed f LEFT JOIN price_copy p ON p.sku = ANY($1)
            """);
        select.Parameters.Add(new() { Value = skus });
        await using var row = await select.ExecuteReaderAsync(ct);
        var (prices, asOf) = (new Dictionary<string, Price>(), DateTimeOffset.MinValue);
        while (await row.ReadAsync(ct))
        {
            asOf = row.GetFieldValue<DateTimeOffset>(3);
            if (!row.IsDBNull(0)) prices[row.GetString(0)] = new Price(row.GetString(0), row.GetDecimal(1), row.GetInt64(2));
        }
        return (prices, asOf);
    }
}

public sealed class Prices(PriceCopy copy, ServiceClients services, TimeProvider clock)
{
    /// <summary>Null when a product does not exist.</summary>
    public async Task<Quote?> QuoteAsync(IReadOnlyList<CheckoutLine> lines, CancellationToken ct)
    {
        var (copies, asOf) = await copy.ReadAsync([.. lines.Select(l => l.Sku)], ct);
        var (now, oldest, priced) = (clock.GetUtcNow(), clock.GetUtcNow(), new List<OrderLine>());
        foreach (var line in lines)
        {
            var mine = copies.GetValueOrDefault(line.Sku);
            var price = await PriceRule.ChooseAsync(mine, now - asOf, () => services.PriceAsync(line.Sku, ct));
            if (price is null) return null;
            if (ReferenceEquals(price, mine) && asOf < oldest) oldest = asOf;
            priced.Add(new OrderLine(line.Sku, line.Quantity, price.Amount));
        }
        return new Quote(priced.Sum(l => l.Quantity * l.UnitPrice), priced, oldest);
    }
}

/// <summary>Events only tell what changed AFTER we subscribed. The first copy is a snapshot; versions make the overlap harmless.</summary>
public sealed class PriceBootstrap(PriceCopy copy, ServiceClients services, ILogger<PriceBootstrap> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var snapshot = await services.AllPricesAsync(ct);
                foreach (var price in snapshot.Prices) await copy.ApplyAsync(price);
                await copy.HeardAsync(snapshot.AsOf);
                return;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
            {
                log.LogInformation("Catalog is not there yet, the price copy stays as it is");
                await Task.Delay(TimeSpan.FromSeconds(1), ct);
            }
        }
    }
}
