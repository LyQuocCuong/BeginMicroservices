using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ShopFlow.Access;

public enum Freshness
{
    /// <summary>For looking: an answer from a few seconds ago is good enough.</summary>
    Recent,
    /// <summary>For changing something: ask now, past every cache. No answer means no.</summary>
    Now,
}

/// <summary>The door of every service. How old may an answer be, and what happens when there is none?</summary>
public sealed class Decisions(AccessClient access, TimeProvider clock, IOptions<AccessOptions> options, ILogger<Decisions> log) : IDisposable
{
    private readonly MemoryCache _answers = new(new MemoryCacheOptions { SizeLimit = 100_000 });
    private sealed record Answer(object Value, DateTimeOffset At);

    public Task<bool> CanAsync(string user, string permission, string target, Freshness freshness, CancellationToken ct, params Fact[] context) =>
        // TODO Lab 17 (5): Freshness.Now must not get an old answer, neither from here nor from OpenFGA.
        RecentAsync($"{user}|{permission}|{target}|{string.Join(',', context.Select(f => $"{f.User}#{f.Relation}"))}",
            () => access.CheckAsync(user, permission, target, context, exact: false, ct));

    public Task<IReadOnlyList<string>> WhichAsync(string user, string permission, string type, CancellationToken ct) =>
        RecentAsync($"{user}|{permission}|every {type}", () => access.ListAsync(user, permission, type, exact: false, ct));

    private async Task<T> RecentAsync<T>(string question, Func<Task<T>> ask) where T : notnull
    {
        var known = _answers.Get<Answer>(question);
        var age = known is null ? TimeSpan.MaxValue : clock.GetUtcNow() - known.At;
        // TODO Lab 17 (5): an answer that is once in here is used for as long as MemoryCache keeps it. Use it only while it is younger than CacheFor.
        if (known is not null) return (T)known.Value;
        // TODO Lab 17 (6): and when OpenFGA does not answer (AccessUnavailableException)? For looking, an answer younger than HelpOutFor is good
        //   enough. Write a warning when you use one. Without any answer the exception goes on and becomes a 503.
        var asked = clock.GetUtcNow();   // before the question: the answer can be this old
        var value = await ask();
        _answers.Set(question, new Answer(value, asked), new MemoryCacheEntryOptions { Size = 1, AbsoluteExpirationRelativeToNow = options.Value.CacheFor + options.Value.HelpOutFor });
        return value;
    }

    public void Dispose() => _answers.Dispose();
}
