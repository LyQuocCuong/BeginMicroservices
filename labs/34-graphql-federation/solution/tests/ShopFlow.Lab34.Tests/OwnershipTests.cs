using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using HotChocolate.Language;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using ShopFlow.Graph;

namespace ShopFlow.Lab34.Tests;

/// <summary>Three teams, one graph. These are the checks that run on the pull request of each of them.</summary>
public sealed class OwnershipTests(GraphFixture graph)
{
    [Theory, InlineData("Catalog"), InlineData("Ordering"), InlineData("Inventory")]
    public void The_schema_in_Git_is_the_schema_of_the_code(string service) =>
        File.ReadAllText(GraphFixture.SchemaFile(service)).ReplaceLineEndings("\n").ShouldBe(graph.ExportedSchema(service), $"Run: .\\lab.ps1 export, and look at the change of {service}.");

    [Fact]
    public async Task Every_document_of_our_clients_fits_the_graph_and_the_limits()
    {
        foreach (var (document, reply) in await ValidateAllAsync(graph.Gateway))
        {
            reply["errors"]?.ToJsonString().ShouldBeNull(document);
            reply["extensions"]!["operationCost"]!["fieldCost"]!.GetValue<double>().ShouldBeLessThanOrEqualTo(1_000, document);
        }
    }

    [Fact]
    public async Task Inventory_cannot_take_the_name_from_Catalog()
    {
        var (ok, output, _) = await graph.ComposeWithAsync("Inventory", schema => schema.Replace("type Product @key(fields: \"id\") {", "type Product @key(fields: \"id\") {\n  name: String!"));

        ok.ShouldBeFalse();
        output.ShouldContain("INVALID_FIELD_SHARING");
        output.ShouldContain("Product.name");
    }

    [Fact]
    public async Task A_field_that_a_phone_still_uses_cannot_disappear_unseen()
    {
        // Composition is happy: nobody else defines Product.name, and a graph without it is a valid graph.
        var (ok, _, archive) = await graph.ComposeWithAsync("Catalog", schema => schema.Replace("  name: String!\n", ""));
        ok.ShouldBeTrue();

        await using var gateway = GraphApp.Build([], builder =>
        {
            builder.WebHost.UseTestServer();
            builder.Configuration.AddInMemoryCollection([new("Gateway", archive), new("Operations", Path.Combine(GraphFixture.Solution, "operations"))]);
        });
        await gateway.StartAsync(TestContext.Current.CancellationToken);

        // Only the documents of the clients know who would be hurt.
        var broken = (await ValidateAllAsync(gateway.GetTestClient())).Where(x => x.Reply["errors"] is not null).Select(x => x.Document);
        broken.ShouldBe(["kiosk/Shelf", "mobile/OrderList", "web/OrderPage", "web/ProductPage"]);
    }

    [Fact]
    public void The_side_door_of_Inventory_is_not_for_customers() =>
        Regex.IsMatch(graph.ExportedSchema("Inventory"), @"productById\(id: Int!\): Product .*@internal").ShouldBeTrue();

    /// <summary>"validate" checks a document and counts its cost, and asks no service.</summary>
    private async Task<List<(string Document, JsonNode Reply)>> ValidateAllAsync(HttpClient gateway)
    {
        List<(string, JsonNode)> replies = [];
        foreach (var document in graph.Documents.All.OrderBy(d => d.Client).ThenBy(d => d.Name))
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"/graphql/persisted/{document.Id}")
            {
                Content = new StringContent(new JsonObject { ["variables"] = Examples(document.Text) }.ToJsonString(), System.Text.Encoding.UTF8, "application/json"),
            };
            request.Headers.Add("GraphQL-Cost", "validate");
            using var response = await gateway.SendAsync(request);
            replies.Add(($"{document.Client}/{document.Name}", JsonNode.Parse(await response.Content.ReadAsStringAsync())!));
        }
        return replies;
    }

    // A value for each variable that has no default, so that a new document needs no work here.
    private static JsonObject Examples(string document)
    {
        var values = new JsonObject();
        foreach (var variable in Utf8GraphQLParser.Parse(document).Definitions.OfType<OperationDefinitionNode>().Single().VariableDefinitions.Where(v => v.DefaultValue is null))
            values[variable.Variable.Name.Value] = variable.Type.NamedType().Name.Value == "Int" ? 7 : "books";
        return values;
    }
}
