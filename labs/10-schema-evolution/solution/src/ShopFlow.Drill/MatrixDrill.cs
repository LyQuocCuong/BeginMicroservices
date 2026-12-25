using System.Net.Http.Json;
using System.Text.Json.Nodes;
using ShopFlow.Streaming;

namespace ShopFlow.Drill;

/// <summary>Asks the registry about eleven changes of version 1, under three rules.</summary>
public sealed class MatrixDrill(Lab lab)
{
    private const string Money = """{ "type": "record", "name": "Money", "fields": [{ "name": "value", "type": "long" }, { "name": "currency", "type": "string" }] }""";
    private static readonly string[] Levels = ["BACKWARD", "FORWARD", "FULL"];

    private static readonly (string Name, Action<JsonArray> Change)[] Changes =
    [
        ("add a field with a default", f => f.Add(Json("""{ "name": "channel", "type": "string", "default": "web" }"""))),
        ("add a field without a default", f => f.Add(Json("""{ "name": "channel", "type": "string" }"""))),
        ("remove a field without a default", f => f.Remove(Field(f, "country"))),
        ("rename a field", f => Field(f, "country")["name"] = "market"),
        ("rename a field, old name as alias", f => { Field(f, "country")["name"] = "market"; Field(f, "market")["aliases"] = new JsonArray("country"); }),
        ("add an enum symbol", f => Field(f, "type")["type"]!["symbols"]!.AsArray().Add("OrderCancelled")),
        ("amount: long -> double", f => Field(f, "amount")["type"] = "double"),
        ("amount: long -> Money", f => Field(f, "amount")["type"] = Json(Money)),
        ("amount: long -> long or Money", f => Field(f, "amount")["type"] = new JsonArray("long", Json(Money))),
        ("keep amount, add total: null or Money", f => f.Add(Json($$"""{ "name": "total", "type": ["null", {{Money}}], "default": null }"""))),
        ("remove amount, add total: Money", f => { f.Remove(Field(f, "amount")); f.Add(Json($$"""{ "name": "total", "type": {{Money}} }""")); }),
    ];

    public Task RunAsync() => lab.UsingTopicAsync("drill-matrix", async (topic, _) =>
    {
        Console.WriteLine($"{"change of version 1",-40}{string.Concat(Levels.Select(l => $"{l,-10}"))}first reason");
        var answers = Changes.ToDictionary(c => c.Name, _ => new List<string>());
        var reasons = new Dictionary<string, string>();
        foreach (var level in Levels)
        {
            await lab.SetLevelAsync(topic, level);
            foreach (var (name, change) in Changes)
            {
                var schema = JsonNode.Parse(OrderSchemas.Text("order-event.v1.avsc"))!;
                change(schema["fields"]!.AsArray());
                using var response = await lab.Http.PostAsJsonAsync(
                    $"compatibility/subjects/{OrderSchemas.SubjectOf(topic)}/versions/latest?verbose=true", new { schema = schema.ToJsonString() });
                var answer = (await response.Content.ReadFromJsonAsync<JsonObject>())!;
                answers[name].Add((bool)answer["is_compatible"]! ? "yes" : "NO");
                if (answer["messages"]?.AsArray() is [{ } reason, ..]) reasons.TryAdd(name, (string)reason!);
            }
        }
        foreach (var (name, given) in answers)
            Console.WriteLine($"{name,-40}{string.Concat(given.Select(a => $"{a,-10}"))}{reasons.GetValueOrDefault(name)}");
    });

    private static JsonNode Json(string text) => JsonNode.Parse(text)!;
    private static JsonNode Field(JsonArray fields, string name) => fields.Single(f => (string)f!["name"]! == name)!;
}
