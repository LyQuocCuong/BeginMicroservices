using Microsoft.Extensions.Options;
using OpenFga.Sdk.Client;
using OpenFga.Sdk.Client.Model;
using OpenFga.Sdk.Exceptions;
using OpenFga.Sdk.Model;

namespace ShopFlow.Access;

/// <summary>Asks OpenFGA. No cache and no policy in here: see <see cref="Decisions"/>.</summary>
public sealed class AccessClient(IHttpClientFactory https, TimeProvider clock, IOptions<AccessOptions> options)
{
    private readonly SemaphoreSlim _connecting = new(1, 1);
    private OpenFgaClient? _client;

    /// <param name="context">Facts that OpenFGA does not store and that count for this one question, for example where an order leaves from.</param>
    /// <param name="exact">Go past every cache inside OpenFGA as well.</param>
    public Task<bool> CheckAsync(string user, string permission, string target, IEnumerable<Fact> context, bool exact, CancellationToken ct) =>
        AskAsync(async client => (await client.Check(new ClientCheckRequest
        {
            User = user, Relation = permission, Object = target,
            ContextualTuples = [.. context.Select(Tuples.From)],
            Context = Now(),
        }, new ClientCheckOptions { Consistency = Consistency(exact) }, ct)).Allowed ?? false, ct);

    /// <summary>Everything of one type for which the user has the permission. Meant for the few big things (warehouses), not for orders.</summary>
    public Task<IReadOnlyList<string>> ListAsync(string user, string permission, string type, bool exact, CancellationToken ct) =>
        AskAsync<IReadOnlyList<string>>(async client =>
        {
            var found = (await client.ListObjects(new ClientListObjectsRequest { User = user, Relation = permission, Type = type, Context = Now() },
                new ClientListObjectsOptions { Consistency = Consistency(exact) }, ct)).Objects;
            // A list that was cut off looks exactly like a complete one. Better no answer than half of one.
            return found.Count < options.Value.ListLimit ? found
                : throw new InvalidOperationException($"{user} has {permission} on {found.Count} or more of type {type}: this list may be incomplete. Filter by something bigger.");
        }, ct);

    /// <summary>The relation "staff until 18:00" is a question about time, so every question must say what time it is.</summary>
    private object Now() => new { now = Tuples.Text(clock.GetUtcNow()) };

    private static ConsistencyPreference Consistency(bool exact) => exact ? ConsistencyPreference.HIGHERCONSISTENCY : ConsistencyPreference.MINIMIZELATENCY;

    /// <summary>Tells "OpenFGA does not answer" apart from "we asked nonsense". The second one is a bug and stays a 500.</summary>
    public async Task<T> AskAsync<T>(Func<OpenFgaClient, Task<T>> ask, CancellationToken ct)
    {
        try { return await ask(await ConnectAsync(ct)); }
        catch (Exception e) when (e is HttpRequestException or FgaApiInternalError or FgaApiRateLimitExceededError
            || e is OperationCanceledException && !ct.IsCancellationRequested)
        {
            throw new AccessUnavailableException("OpenFGA does not answer", e);
        }
    }

    // The store is looked up by name and the newest model is taken once, when the process asks for the first time. From then on
    // both ids are fixed: a new model reaches a running service only with its next start.
    private async Task<OpenFgaClient> ConnectAsync(CancellationToken ct)
    {
        if (_client is { } ready) return ready;
        await _connecting.WaitAsync(ct);
        try { return _client ??= await Stores.OpenAsync(https.CreateClient(nameof(AccessClient)), options.Value.ApiUrl, options.Value.Store, ct); }
        finally { _connecting.Release(); }
    }
}

public static class Tuples
{
    public static string Text(DateTimeOffset time) => time.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.ffffff'Z'", System.Globalization.CultureInfo.InvariantCulture);

    public static ClientTupleKey From(Fact fact) => new()
    {
        User = fact.User, Relation = fact.Relation, Object = fact.Object,
        Condition = fact.Until is { } end ? new RelationshipCondition("until", new { end = Text(end) }) : null,
    };

    public static ClientTupleKeyWithoutCondition KeyOf(Fact fact) => new() { User = fact.User, Relation = fact.Relation, Object = fact.Object };
}
