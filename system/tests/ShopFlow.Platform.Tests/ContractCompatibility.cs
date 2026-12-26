using System.Text.Json.Nodes;

namespace ShopFlow.Platform.Tests;

/// <summary>
/// The rule FULL_TRANSITIVE of a schema registry, for our one contract file (Lab 10): old readers understand new events, and new
/// readers understand every event that was ever published. What is allowed: a new message, a new OPTIONAL property, other words in
/// a description. Everything else is a new message type (".v2").
/// </summary>
public static class ContractCompatibility
{
    private static readonly string[] JustWords = ["description", "title", "summary", "examples"];
    private static readonly string[] LookedAtOneByOne = ["properties", "required", "items", "allOf", "$ref"];

    /// <summary>Empty: compatible.</summary>
    public static IReadOnlyList<string> Problems(JsonObject published, JsonObject current)
    {
        List<string> problems = [];
        foreach (var (key, was) in (JsonObject)published["channels"]!)
            if ((string?)current["channels"]![key]?["address"] != (string?)was!["address"]) problems.Add($"channel {key}: moved or removed");

        var now = Messages(current);
        foreach (var (name, was) in Messages(published))
        {
            if (!now.TryGetValue(name, out var message)) { problems.Add($"{name}: removed"); continue; }
            if ((string?)message["contentType"] != (string?)was["contentType"]) problems.Add($"{name}: other content type");
            Compare(name, was["payload"], message["payload"]);
        }
        return problems;

        void Compare(string path, JsonNode? oldNode, JsonNode? newNode)
        {
            if (oldNode is null && newNode is null) return;
            if (Resolve(published, oldNode) is not { } was || Resolve(current, newNode) is not { } now) { problems.Add($"{path}: removed or added"); return; }

            foreach (var keyword in was.Concat(now).Select(p => p.Key).Distinct().Except(JustWords).Except(LookedAtOneByOne))
                if (!JsonNode.DeepEquals(was[keyword], now[keyword])) problems.Add($"{path}: {keyword} changed");

            var (oldProperties, newProperties) = (was["properties"] as JsonObject ?? [], now["properties"] as JsonObject ?? []);
            var (wasRequired, isRequired) = (Required(was), Required(now));
            foreach (var (property, value) in oldProperties)
            {
                if (newProperties[property] is not { } same) { problems.Add($"{path}.{property}: removed"); continue; }
                if (wasRequired.Contains(property) && !isRequired.Contains(property)) problems.Add($"{path}.{property}: not required any more, old readers count on it");
                if (!wasRequired.Contains(property) && isRequired.Contains(property)) problems.Add($"{path}.{property}: required now, old events may not have it");
                Compare($"{path}.{property}", value, same);
            }
            foreach (var added in newProperties.Select(p => p.Key).Where(p => !oldProperties.ContainsKey(p) && isRequired.Contains(p)))
                problems.Add($"{path}.{added}: new and required, old events do not have it");

            Compare($"{path}[]", was["items"], now["items"]);
            var (oldParts, newParts) = (was["allOf"] as JsonArray ?? [], now["allOf"] as JsonArray ?? []);
            for (var i = 0; i < Math.Max(oldParts.Count, newParts.Count); i++)
                Compare(path, oldParts.ElementAtOrDefault(i), newParts.ElementAtOrDefault(i));
        }
    }

    private static Dictionary<string, JsonNode> Messages(JsonObject document) =>
        ((JsonObject)document["components"]!["messages"]!).ToDictionary(m => (string)m.Value!["name"]!, m => m.Value!);

    private static HashSet<string> Required(JsonObject schema) => [.. (schema["required"] as JsonArray ?? []).Select(r => (string)r!)];

    private static JsonObject? Resolve(JsonObject document, JsonNode? schema) => (string?)schema?["$ref"] is { } reference
        ? (JsonObject?)document["components"]!["schemas"]![reference["#/components/schemas/".Length..]]
        : (JsonObject?)schema;
}
