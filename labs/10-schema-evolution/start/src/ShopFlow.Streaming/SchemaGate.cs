using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace ShopFlow.Streaming;

/// <param name="Level">The rule of the subject, e.g. BACKWARD_TRANSITIVE.</param>
/// <param name="Reasons">Empty when the schema may be merged.</param>
public sealed record GateAnswer(string Level, IReadOnlyList<string> Reasons)
{
    public bool Passed => Reasons.Count == 0;
}

/// <summary>Asks the registry BEFORE the merge what it would say after it.</summary>
/// <param name="http">Base address: http://host/apis/ccompat/v7/</param>
public sealed class SchemaGate(HttpClient http)
{
    public async Task<GateAnswer> CheckAsync(string subject, string schema, CancellationToken ct = default)
    {
        // TODO Lab 10 (2): ask the registry, answer with the level and the reasons (no reasons = passed).
        //   - GET config/{subject}?defaultToGlobal=true gives the level. 404: the subject does not exist, probably a typo. NONE: nothing is checked.
        //     Both must be refused, because the compatibility endpoint would say "true"
        //   - POST compatibility/subjects/{subject}/versions?verbose=true with { schema }. Not ".../versions/latest": why?
        //   - status 422 = not a valid schema. Any other error must throw: a gate that cannot ask must not say yes
        //   - the two records below fit the answers
        await Task.CompletedTask;
        throw new NotImplementedException("TODO Lab 10 (2)");
    }

    private sealed record Config([property: JsonPropertyName("compatibilityLevel")] string Level);
    private sealed record Compatibility([property: JsonPropertyName("is_compatible")] bool IsCompatible, string[]? Messages);
}
