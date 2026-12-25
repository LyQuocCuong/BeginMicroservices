using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Confluent.SchemaRegistry;
using ShopFlow.Streaming;

namespace ShopFlow.Lab10.Tests;

public sealed class GateTests(LabFixture lab) : LabTest(lab)
{
    private const string V2 = "order-event.v2.avsc", Swap = "order-event.v2-swap.avsc";
    private SchemaGate Gate => new(Lab.Http);

    [Fact]
    public async Task Version_2_can_be_registered_next_to_version_1() => await RegisterAsync(OrderSchemas.Text(V2));

    [Fact]
    public async Task The_gate_lets_version_2_pass()
    {
        var answer = await Gate.CheckAsync(Subject, OrderSchemas.Text(V2), Ct);

        (answer.Passed, answer.Level).ShouldBe((true, "BACKWARD_TRANSITIVE"), string.Join("; ", answer.Reasons));
    }

    [Fact]
    public async Task The_gate_refuses_a_number_that_becomes_an_object()
    {
        var answer = await Gate.CheckAsync(Subject, OrderSchemas.Text(Swap), Ct);

        answer.Passed.ShouldBeFalse();
        answer.Reasons.ShouldContain(r => r.Contains("RECORD not compatible with writer type: LONG"));
    }

    [Fact]
    public async Task The_gate_compares_with_every_version_not_only_the_last_one()
    {
        // v1 has no channel, then one with a default is added, then somebody drops the default. The topic still holds events of v1.
        await RegisterAsync(WithChannel("""{ "name": "channel", "type": "string", "default": "web" }"""));
        var third = WithChannel("""{ "name": "channel", "type": "string" }""");

        (await Lab.Registry.IsCompatibleAsync(Subject, new Confluent.SchemaRegistry.Schema(third, SchemaType.Avro))).ShouldBeTrue("the client asks only about the latest version");
        (await Gate.CheckAsync(Subject, third, Ct)).Passed.ShouldBeFalse();
    }

    [Fact]
    public async Task The_gate_refuses_a_subject_that_does_not_exist()
    {
        var typo = Subject.Replace("orders", "order");

        (await Lab.Registry.IsCompatibleAsync(typo, new Confluent.SchemaRegistry.Schema("\"string\"", SchemaType.Avro))).ShouldBeTrue("nothing to compare with");
        (await Gate.CheckAsync(typo, OrderSchemas.Text(V2), Ct)).Passed.ShouldBeFalse();
    }

    [Fact]
    public async Task The_gate_refuses_a_subject_whose_check_is_turned_off()
    {
        await SetLevelAsync("NONE");

        (await Gate.CheckAsync(Subject, OrderSchemas.Text(V2), Ct)).Passed.ShouldBeFalse();
    }

    [Theory]
    [InlineData(V2, 0)]
    [InlineData(Swap, 1)]
    [InlineData("no-such-file.avsc", 2)]
    public async Task The_ci_step_answers_with_an_exit_code(string file, int expected)
    {
        var start = new ProcessStartInfo("dotnet",
            [Path.Combine(AppContext.BaseDirectory, "ShopFlow.SchemaCheck.dll"), "check", "--subject", Subject, "--file", Path.Combine(AppContext.BaseDirectory, "Schemas", file)])
        { RedirectStandardOutput = true, RedirectStandardError = true, Environment = { ["LAB10_REGISTRY"] = Lab.RegistryUrl } };
        using var process = Process.Start(start)!;
        var output = await process.StandardOutput.ReadToEndAsync(Ct);
        await process.WaitForExitAsync(Ct);

        process.ExitCode.ShouldBe(expected, output);
    }

    // What the registry itself says, without our code. (new schema, old schema) → level → verdict
    [Theory]
    [InlineData("add optional", true, true)]
    [InlineData("add required", false, true)]
    [InlineData("remove required", true, false)]
    [InlineData("swap amount", false, false)]
    [InlineData("amount: number or Money", true, false)]
    public async Task Backward_and_forward_are_different_questions(string change, bool backward, bool forward)
    {
        var schema = change switch
        {
            "add optional" => WithChannel("""{ "name": "channel", "type": "string", "default": "web" }"""),
            "add required" => WithChannel("""{ "name": "channel", "type": "string" }"""),
            "remove required" => Without("country"),
            "swap amount" => OrderSchemas.Text(Swap),
            _ => Union(),
        };

        (await AskAsync("BACKWARD")).ShouldBe(backward);
        (await AskAsync("FORWARD")).ShouldBe(forward);
        (await AskAsync("FULL")).ShouldBe(backward && forward);

        async Task<bool> AskAsync(string level)
        {
            await SetLevelAsync(level);
            using var response = await Lab.Http.PostAsJsonAsync($"compatibility/subjects/{Subject}/versions/latest", new { schema }, Ct);
            return (await response.Content.ReadFromJsonAsync<JsonObject>(Ct))!["is_compatible"]!.GetValue<bool>();
        }
    }

    private static string WithChannel(string field) => Change(fields => fields.Add(JsonNode.Parse(field)));
    private static string Without(string name) => Change(fields => fields.Remove(fields.Single(f => (string)f!["name"]! == name)));
    private static string Union() => Change(fields =>
    {
        var swapped = JsonNode.Parse(OrderSchemas.Text(Swap))!["fields"]!.AsArray().Single(f => (string)f!["name"]! == "amount")!["type"]!.DeepClone();
        fields.Single(f => (string)f!["name"]! == "amount")!["type"] = new JsonArray("long", swapped);
    });

    private static string Change(Action<JsonArray> change)
    {
        var schema = JsonNode.Parse(OrderSchemas.Text("order-event.v1.avsc"))!;
        change(schema["fields"]!.AsArray());
        return schema.ToJsonString();
    }
}
