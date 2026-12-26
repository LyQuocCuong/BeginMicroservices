using System.Text.Json;
using Polly.Timeout;
using ShopFlow.ServiceDefaults;

namespace ShopFlow.Web.Bff;

/// <summary>What a page could not get. The browser shows "stock is temporarily unavailable" instead of guessing.</summary>
public sealed record MissingSection(string Section, string Reason);

public static class OptionalSection
{
    /// <summary>For the parts a page can do without: a failure becomes an entry in its list of missing sections (Lab 06).</summary>
    public static async Task<(T? Value, MissingSection? Missing)> OptionalAsync<T>(
        this ILogger log, string section, Func<Task<T>> load, CancellationToken ct) where T : class
    {
        try { return (await load(), null); }
        catch (Exception e) when (e.IsUnavailable(ct) || e is JsonException)
        {
            var reason = e is TimeoutRejectedException ? "timeout" : "error";
            log.LogWarning("Page without {Section}: {Reason}", section, reason);
            return (null, new(section, reason));
        }
    }
}
