using ShopFlow.GameDay;

namespace ShopFlow.Lab32.Tests;

/// <summary>An experiment is code, and it can have bugs that hurt more than the bugs it looks for.</summary>
public sealed class ExperimentTests
{
    public static TheoryData<string> Experiments => [.. Directory.GetFiles(Path.Combine(Lab.Root, "k8s", "experiments")).Select(f => Path.GetFileName(f)!)];

    [Theory, MemberData(nameof(Experiments))]
    public void It_says_exactly_what_it_breaks(string file)
    {
        var chaos = Node.Read(Lab.File($"k8s/experiments/{file}")).Single();
        foreach (var selector in new[] { chaos["spec"]["selector"], chaos["spec"]["target"]["selector"] }.Where(s => s.Exists))
        {
            selector["namespaces"].Items.Select(n => n.Text).ShouldBe(["shop"]);
            selector["labelSelectors"]["app"].Exists.ShouldBeTrue("without a label it takes every pod of the namespace");
        }
    }

    [Theory, MemberData(nameof(Experiments))]
    public void It_ends_by_itself(string file)
    {
        var chaos = Node.Read(Lab.File($"k8s/experiments/{file}")).Single();
        if (chaos["spec"]["action"].Text == "pod-kill") return;                      // a dead pod is dead. Kubernetes starts another one.
        chaos["spec"]["duration"].Text.ShouldNotBeNull("the laptop that started it may die too").ShouldEndWith("s");
    }

    [Theory]
    [InlineData("2-slow-cache | breaks | slow is no error", true)]
    [InlineData("2-slow-cache | maybe | who knows", false)]
    [InlineData("2-slow-cache | holds |", false)]
    [InlineData("# 2-slow-cache | holds | an example", false)]
    [InlineData("1-pod-kill | holds | two pods", false)]
    public void Without_a_prediction_there_is_no_experiment(string line, bool found) => (Predictions.Find([line], "2-slow-cache") is not null).ShouldBe(found);

    [Theory]
    [InlineData("True", "True", true)]
    [InlineData("True", "False", false)]
    [InlineData("False", "True", false)]
    public void Chaos_that_has_found_nobody_is_no_chaos(string selected, string injected, bool expected) => Cluster.IsInjected($$"""
        { "status": { "conditions": [ { "type": "Selected", "status": "{{selected}}" }, { "type": "AllInjected", "status": "{{injected}}" } ] } }
        """).ShouldBe(expected);

    [Fact]
    public void The_books_find_who_has_paid_for_nothing()
    {
        var books = new Books(new HashSet<string> { "a" }, new HashSet<string> { "b", "c" }, new HashSet<string> { "a", "b", "x" });
        (books.ChargedWithoutOrder, books.PaidWithoutCharge, books.NotCollectedYet).ShouldBe((1, 0, 1));
    }
}
