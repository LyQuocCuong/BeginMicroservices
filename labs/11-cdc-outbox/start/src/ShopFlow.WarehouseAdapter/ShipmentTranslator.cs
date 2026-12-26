using System.Text.Json;

namespace ShopFlow.WarehouseAdapter;

/// <summary>The old table no longer looks the way we know it. Somebody has to look; guessing would publish nonsense.</summary>
public sealed class LegacyContractException(string message) : Exception(message);

/// <summary>
/// Anti-corruption layer: the ONLY place that knows shp_dlv, its codes and its clock.
/// Input: a row change as Debezium writes it. Output: an event of ours, or null when nothing happened that others care about.
/// </summary>
public static class ShipmentTranslator
{
    private static readonly TimeSpan Vietnam = TimeSpan.FromHours(7);
    private static readonly Dictionary<string, string> Carriers = new() { ["G"] = "GHN", ["V"] = "Viettel Post", ["S"] = "SPX" };

    public static ShipmentEvent? Translate(string? change)
    {
        // TODO Lab 11 (6): read { "op": ..., "after": { dlv_no, ord_ref, carr_cd, stat_cd, upd_ts } } and decide.
        // op c, u, r (snapshot) count; a delete or an empty message does not. stat_cd S = dispatched, R = returned, N P X = nothing to say.
        // Any other code, or a missing column (see Column below): LegacyContractException.
        // EventId must be the same whenever the same row is read again: ShipmentEvent.IdFrom("warehouse/<number>/<status>").
        // upd_ts is microseconds since 1970 of the VIETNAM clock, not UTC.
        throw new NotImplementedException("TODO Lab 11 (6)");
    }

    private static JsonElement Column(JsonElement row, string name) =>
        row.TryGetProperty(name, out var value) ? value : throw new LegacyContractException($"column {name} is gone");
}
