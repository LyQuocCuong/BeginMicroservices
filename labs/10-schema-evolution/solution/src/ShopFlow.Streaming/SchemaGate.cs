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
        // Two silent holes: "latest" calls every schema compatible when the subject does not exist (a typo), and NONE accepts everything.
        using var config = await http.GetAsync($"config/{subject}?defaultToGlobal=true", ct);
        if (config.StatusCode == HttpStatusCode.NotFound) return new GateAnswer("?", [$"Subject {subject} does not exist. A typo? A new subject needs its first version registered."]);
        config.EnsureSuccessStatusCode();
        var level = (await config.Content.ReadFromJsonAsync<Config>(ct))!.Level;
        if (level == "NONE") return new GateAnswer(level, [$"The compatibility level of {subject} is NONE, so nothing is checked"]);

        // ".../versions" compares with ALL versions, ".../versions/latest" only with the last one. The topic still holds events of all of them.
        using var answer = await http.PostAsJsonAsync($"compatibility/subjects/{subject}/versions?verbose=true", new { schema }, ct);
        if (answer.StatusCode == HttpStatusCode.UnprocessableEntity) return new GateAnswer(level, ["This is not a valid Avro schema"]);
        answer.EnsureSuccessStatusCode();
        var result = (await answer.Content.ReadFromJsonAsync<Compatibility>(ct))!;
        return new GateAnswer(level, result.IsCompatible ? [] : result.Messages is { Length: > 0 } reasons ? reasons : ["Incompatible, without a reason"]);
    }

    private sealed record Config([property: JsonPropertyName("compatibilityLevel")] string Level);
    private sealed record Compatibility([property: JsonPropertyName("is_compatible")] bool IsCompatible, string[]? Messages);
}
