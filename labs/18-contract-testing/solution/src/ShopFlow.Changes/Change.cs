using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace ShopFlow.Changes;

/// <summary>
/// Lab device, not something for production. It stands for a commit that changes what a service sends, so that you can build
/// "Catalog without unitsPerBox" with a setting instead of a branch. "drop-price" removes a field, "text-price" sends it as text.
/// </summary>
public static class Change
{
    public static void Apply(JsonSerializerOptions json, string? change)
    {
        if (change is null || change.IndexOf('-') is not (> 0 and var dash)) return;
        var (what, field) = (change[..dash], change[(dash + 1)..]);
        json.TypeInfoResolver = (json.TypeInfoResolver ?? new DefaultJsonTypeInfoResolver()).WithAddedModifier(type =>
        {
            if (type.Kind != JsonTypeInfoKind.Object || type.Properties.FirstOrDefault(p => p.Name == field) is not { } property) return;
            if (what == "drop") type.Properties.Remove(property);
            if (what == "text") property.NumberHandling = JsonNumberHandling.WriteAsString | JsonNumberHandling.AllowReadingFromString;
        });
    }
}
