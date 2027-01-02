using System.Text.Json.Nodes;
using ShopFlow.Graph;

namespace ShopFlow.Lab34.Tests;

/// <summary>Who may send which query.</summary>
public sealed class DoorTests(GraphFixture graph)
{
    private const string Own = "{ products(first: 3) { id } }";

    [Theory, InlineData(null), InlineData("wrong-key"), InlineData("")]
    public async Task A_query_that_we_do_not_know_does_not_run(string? key)
    {
        var reply = await graph.AskAsync(Own, key: key);

        reply.Data.ShouldBeNull();
        reply.Code.ShouldBe("HC0067");
        reply.Sql.ShouldBe(new Statements(0, 0, 0));
    }

    [Fact]
    public async Task A_partner_with_a_key_may_write_his_own() => (await graph.AskAsync(Own)).Data!["products"]!.AsArray().Count.ShouldBe(3);

    [Fact]
    public async Task What_a_partner_has_sent_does_not_become_a_document_for_everybody()
    {
        const string query = "{ products(first: 4) { id } }";
        (await graph.AskAsync(query)).Errors.ShouldBeEmpty();

        (await graph.AskAsync(query, key: null)).Code.ShouldBe("HC0067");
        (await graph.SendAsync("/graphql", new JsonObject { ["id"] = TrustedDocuments.IdOf(query) })).Data.ShouldBeNull();
    }

    [Fact]
    public void The_id_does_not_change_with_the_line_ends_of_Git()
    {
        var directory = Directory.CreateTempSubdirectory("sf34-doc-");
        try
        {
            File.WriteAllText(Path.Combine(directory.CreateSubdirectory("unix").FullName, "A.graphql"), "{\n  a\n}\n");
            File.WriteAllText(Path.Combine(directory.CreateSubdirectory("windows").FullName, "A.graphql"), "{\r\n  a\r\n}\r\n");

            TrustedDocuments.Load(directory.FullName).All.Select(document => document.Id).Distinct().Count().ShouldBe(1);
        }
        finally { directory.Delete(recursive: true); }
    }
}
