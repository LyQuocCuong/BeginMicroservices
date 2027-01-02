using System.Diagnostics;
using HotChocolate.Language;

namespace ShopFlow.Lab34.Tests;

/// <summary>What a partner with a key can do to us.</summary>
public sealed class LimitTests(GraphFixture graph)
{
    [Fact]
    public async Task A_deep_query_is_refused_before_anybody_works_for_it()
    {
        var reply = await graph.AskAsync("{ products(first: 50) " + string.Concat(Enumerable.Repeat("{ boughtTogether(first: 10) ", 5)) + "{ id }" + string.Concat(Enumerable.Repeat(" }", 6)));

        reply.Data.ShouldBeNull();
        reply.Sql.ShouldBe(new Statements(0, 0, 0));
    }

    [Fact]
    public async Task A_query_that_is_not_deep_but_expensive_is_refused_too()
    {
        var reply = await graph.AskAsync("{ products(first: 50) { boughtTogether(first: 10) { boughtTogether(first: 10) { id } } } }");

        reply.Code.ShouldBe("HC0047");
        reply.Sql.ShouldBe(new Statements(0, 0, 0));
    }

    [Fact]
    public async Task A_cheap_query_cannot_keep_the_gateway_busy_with_planning()
    {
        var fields = Enumerable.Range(1, 14).Select(i => $"a{i}: productById(id: {i}) {{ id name available boughtTogether(first: 1) {{ id name available }} }}");
        var query = $"{{ {string.Join(' ', fields)} }}";

        // No limit on cost sees it...
        (await graph.AskAsync(query, cost: "validate")).Extensions!["operationCost"]!["fieldCost"]!.GetValue<double>().ShouldBeLessThan(1_000);
        // ...and it still has to end soon. The timeout of a request is 5 seconds.
        var clock = Stopwatch.StartNew();
        (await graph.AskAsync(query)).Data.ShouldBeNull();
        clock.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(3));
    }

    [Fact]
    public async Task A_partner_can_still_do_honest_work()
    {
        var reply = await graph.AskAsync("""{ products(category: "books", first: 20) { id name price available boughtTogether(first: 1) { id } } }""");

        reply.Errors.ShouldBeEmpty();
        reply.Data!["products"]!.AsArray().Count.ShouldBe(20);
    }

    [Fact]
    public async Task Nobody_gets_more_than_a_page()
    {
        // The limit on cost is an estimate. The service has to keep its own promise.
        var reply = await graph.AskAsync("{ products(first: 90) { id } }");

        reply.Data!["products"]!.AsArray().Count.ShouldBe(50);
    }

    [Theory, InlineData("Catalog"), InlineData("Ordering"), InlineData("Inventory")]
    public void Every_list_says_how_long_it_can_get(string service)
    {
        // A list without a size counts as endless, and then the gateway refuses every page that uses it.
        var lists = Utf8GraphQLParser.Parse(graph.ExportedSchema(service)).Definitions.OfType<ObjectTypeDefinitionNode>()
            .SelectMany(type => type.Fields.Select(field => (Type: type.Name.Value, Field: field)))
            .Where(x => x.Field.Type.IsListType() || x.Field.Type.InnerType().IsListType());

        foreach (var (type, field) in lists)
            field.Directives.Select(directive => directive.Name.Value).ShouldContain("listSize", $"{service}: {type}.{field.Name.Value}");
    }
}
