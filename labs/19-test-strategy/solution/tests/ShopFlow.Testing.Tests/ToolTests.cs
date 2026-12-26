using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using ShopFlow.FlakyHunter;

namespace ShopFlow.Testing.Tests;

/// <summary>Everybody trusts these tools, so they have tests of their own.</summary>
public sealed class WaitTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task It_returns_as_soon_as_the_answer_is_good_and_not_when_the_time_is_over()
    {
        var (asked, watch) = (0, Stopwatch.StartNew());
        (await Wait.UntilAsync(() => Task.FromResult(++asked), n => n == 3, Ct)).ShouldBe(3);
        watch.Elapsed.ShouldBeLessThan(Wait.Limit / 2);
    }

    [Fact]
    public async Task When_it_gives_up_it_says_what_it_wanted_and_what_it_saw_last()
    {
        var error = await Should.ThrowAsync<WaitTimeoutException>(() =>
            Wait.UntilAsync(() => Task.FromResult("AwaitingPayment"), status => status == "Paid", Ct, TimeSpan.FromMilliseconds(100)));
        error.Message.ShouldContain("status == \"Paid\"");
        error.Message.ShouldContain("AwaitingPayment");
    }

    [Fact]
    public async Task A_service_that_is_not_up_yet_is_a_reason_to_wait_and_a_bug_in_the_test_is_not()
    {
        var asked = 0;
        (await Wait.UntilAsync(() => ++asked < 3 ? throw new HttpRequestException("refused") : Task.FromResult("up"), a => a == "up", Ct)).ShouldBe("up");
        await Should.ThrowAsync<InvalidOperationException>(() => Wait.UntilAsync<string>(() => throw new InvalidOperationException(), _ => true, Ct));
    }
}

public sealed class FakeCatalogTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Its_answer_has_exactly_the_fields_of_the_contract()
    {
        await using var fake = (await FakeCatalog.StartAsync()).Sells("CUP-07", 65_000);
        using var http = new HttpClient { BaseAddress = new Uri(fake.Url) };
        var answer = (await http.GetFromJsonAsync<JsonObject>("/products/CUP-07", Ct))!;
        answer.Select(f => f.Key).ShouldBe(Contract.Read("catalog-product.json").Select(f => f.Key));
        (answer["sku"]!.GetValue<string>(), answer["unitPrice"]!.GetValue<int>()).ShouldBe(("CUP-07", 65_000));
        (await http.GetAsync("/products/TEA-99", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public void Nobody_can_give_it_a_field_the_contract_does_not_have() =>
        Should.Throw<InvalidOperationException>(() => Contract.Set(Contract.Read("catalog-product.json"), "price", 1));

    [Fact]
    public async Task Troubles_come_once_and_in_the_order_they_were_asked_for()
    {
        await using var fake = (await FakeCatalog.StartAsync()).Fails(status: 503).HangsUp().BreaksOffHalfway().NeverAnswers();
        using var http = new HttpClient { BaseAddress = new Uri(fake.Url), Timeout = TimeSpan.FromSeconds(1) };
        (await http.GetAsync("/products/TEA-01", Ct)).StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        await Should.ThrowAsync<HttpRequestException>(() => http.GetAsync("/products/TEA-01", Ct));
        await Should.ThrowAsync<HttpRequestException>(() => http.GetAsync("/products/TEA-01", Ct));
        await Should.ThrowAsync<TaskCanceledException>(() => http.GetAsync("/products/TEA-01", Ct));
        (await http.GetAsync("/products/TEA-01", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        fake.Calls.ShouldBe(5);
    }
}

public sealed class FlakyHunterTests
{
    private static XDocument Run(params (string Name, string Result)[] tests) =>
        new(new XElement("assemblies", tests.Select(t => new XElement("test", new XAttribute("name", t.Name), new XAttribute("result", t.Result), new XAttribute("time", "0.5")))));

    [Fact]
    public void Sometimes_red_is_flaky_and_always_red_is_broken()
    {
        var report = Report.Read([Run(("a", "Pass"), ("b", "Fail"), ("c", "Pass"), ("d", "Skip")), Run(("a", "Pass"), ("b", "Fail"), ("c", "Fail"), ("d", "Skip"))]);
        report.Select(t => (t.Name, t.Verdict)).ShouldBe([("b", Verdict.Broken), ("c", Verdict.Flaky), ("a", Verdict.Stable)]);
    }

    [Fact]
    public void Many_tests_that_are_nearly_always_green_make_a_suite_that_is_not()
    {
        var tests = Enumerable.Range(0, 100).Select(i => new TestRuns($"t{i}", 99, 1, default));
        Report.ChanceOfGreen(tests).ShouldBe(0.366, 0.001);
    }

    [Theory]
    [InlineData(0.5, 5)]
    [InlineData(0.05, 59)]
    [InlineData(0.01, 299)]
    public void A_rare_failure_needs_many_runs(double rate, int runs) => Report.RunsNeeded(rate).ShouldBe(runs);
}

public sealed class IsolationTests
{
    [Fact]
    public async Task No_two_tests_ever_get_the_same_database_or_the_same_queues()
    {
        await using var infrastructure = new Infrastructure();
        (await infrastructure.NewDatabaseAsync()).ShouldNotBe(await infrastructure.NewDatabaseAsync());
        Infrastructure.NewPrefix().ShouldNotBe(Infrastructure.NewPrefix());
    }
}
