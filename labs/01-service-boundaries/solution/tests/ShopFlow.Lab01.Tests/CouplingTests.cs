using ShopFlow.Coupling;

namespace ShopFlow.Lab01.Tests;

public sealed class CouplingTests
{
    private static readonly ServiceMap Map = new("test", new Dictionary<string, string[]>
    {
        ["Catalog"] = ["src/Product/"],
        ["Ordering"] = ["src/Order/", "src/Product/ProductPrice"],
        ["Payment"] = ["src/Payment/"],
    });

    [Fact]
    public void The_git_log_becomes_changes_with_their_files()
    {
        var changes = GitLog.Parse(["--a1|SF-1: Friday promotion", "src/Order/Cart.cs", "src/Product/Promotion.cs", "", "--b2|Merge | no files"]);

        changes.Count.ShouldBe(2);
        changes[0].Subject.ShouldBe("SF-1: Friday promotion");
        changes[0].Files.ShouldBe(["src/Order/Cart.cs", "src/Product/Promotion.cs"]);
        changes[1].Files.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("src/Product/ProductImages.cs", "Catalog")]
    [InlineData("src/Product/ProductPrice.cs", "Ordering")]   // the longer prefix wins over src/Product/
    [InlineData("README.md", null)]
    public void A_file_belongs_to_the_service_with_the_longest_matching_prefix(string file, string? service) =>
        Map.ServiceOf(file).ShouldBe(service);

    [Fact]
    public void The_report_counts_how_many_services_each_change_touches()
    {
        var report = CouplingReport.Build(
        [
            Change("src/Order/Cart.cs", "src/Product/ProductPrice.cs"),        // Ordering
            Change("src/Order/Cart.cs", "src/Product/ProductImages.cs"),       // Ordering + Catalog
            Change("src/Payment/Refund.cs"),                                   // Payment
            Change("src/Order/Order.cs", "src/Payment/Refund.cs", "src/Product/ProductImages.cs"),   // all three
        ], Map);

        report.Changes.ShouldBe(4);
        report.ServicesPerChange.ShouldBe(7 / 4.0);
        report.SingleServiceShare.ShouldBe(0.5);
        report.LargestServiceShare.ShouldBe(0.75);
    }

    [Fact]
    public void Co_change_strength_is_together_divided_by_either()
    {
        var report = CouplingReport.Build(
        [
            Change("src/Order/Cart.cs", "src/Product/ProductImages.cs"),
            Change("src/Order/Cart.cs"),
            Change("src/Order/Cart.cs"),
            Change("src/Product/ProductImages.cs"),
        ], Map);

        report.CoChanges.ShouldHaveSingleItem().ShouldBe(new CoChange("Catalog", "Ordering", Together: 1, Strength: 0.25));
    }

    [Fact]
    public void Huge_commits_and_files_nobody_owns_do_not_count()
    {
        var reformat = Change([.. Enumerable.Range(0, 40).Select(i => $"src/{(i % 2 == 0 ? "Order" : "Payment")}/File{i}.cs")]);

        CouplingReport.Build([reformat, Change("README.md"), Change("src/Order/Cart.cs")], Map).Changes.ShouldBe(1);
    }

    private static Change Change(params string[] files) => new("id", "subject", files);
}
