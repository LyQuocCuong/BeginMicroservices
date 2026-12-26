using System.Text.Json.Nodes;

namespace ShopFlow.Testing;

/// <summary>Examples of answers, in contracts/. A small stand-in for the pact files of Lab 18.</summary>
public static class Contract
{
    public static JsonObject Read(string name)
    {
        using var file = typeof(Contract).Assembly.GetManifestResourceStream(name) ?? throw new FileNotFoundException($"No contract {name}");
        return JsonNode.Parse(file)!.AsObject();
    }

    /// <summary>A fake that invents a field is how fakes begin to lie, so this refuses.</summary>
    public static void Set(JsonObject example, string field, JsonNode value)
    {
        if (!example.ContainsKey(field)) throw new InvalidOperationException($"The contract has no field '{field}'. Change the contract first, together with the team that gives the answer.");
        example[field] = value;
    }

    /// <summary>What is in the contract but missing in the real answer, or has another type there. More fields than promised are fine.</summary>
    public static IReadOnlyList<string> Broken(JsonObject promised, JsonObject real) =>
        [.. promised.Where(f => real[f.Key]?.GetValueKind() != f.Value?.GetValueKind()).Select(f => $"{f.Key}: promised {f.Value?.GetValueKind()}, got {real[f.Key]?.GetValueKind().ToString() ?? "nothing"}")];
}
