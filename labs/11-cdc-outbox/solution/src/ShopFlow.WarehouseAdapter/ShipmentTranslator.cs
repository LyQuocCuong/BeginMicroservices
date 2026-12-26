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
        if (string.IsNullOrEmpty(change)) return null;                                  // tombstone after a DELETE
        using var json = JsonDocument.Parse(change);
        // c = insert, u = update, r = read by the snapshot. A deleted row is housekeeping of the old program.
        if (json.RootElement.GetProperty("op").GetString() is not ("c" or "u" or "r")) return null;
        var row = json.RootElement.GetProperty("after");

        var status = Column(row, "stat_cd").GetString();
        ShipmentEventType? type = status switch
        {
            "S" => ShipmentEventType.ShipmentDispatched,
            "R" => ShipmentEventType.ShipmentReturned,
            "N" or "P" or "X" => null,                                                  // new, packed, cancelled: nobody outside needs it
            _ => throw new LegacyContractException($"unknown stat_cd '{status}'"),
        };
        if (type is null) return null;

        var number = Column(row, "dlv_no").GetInt32();
        var carrier = Column(row, "carr_cd").GetString()!;
        // Debezium sends "timestamp" as microseconds and has to pretend that it was UTC. The old program wrote Vietnam time.
        var local = DateTime.UnixEpoch.AddMicroseconds(Column(row, "upd_ts").GetInt64());
        return new ShipmentEvent(
            ShipmentEvent.IdFrom($"warehouse/{number}/{status}"), Column(row, "ord_ref").GetString()!, number, type.Value,
            Carriers.GetValueOrDefault(carrier, carrier), new DateTimeOffset(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), Vietnam));
    }

    private static JsonElement Column(JsonElement row, string name) =>
        row.TryGetProperty(name, out var value) ? value : throw new LegacyContractException($"column {name} is gone");
}
