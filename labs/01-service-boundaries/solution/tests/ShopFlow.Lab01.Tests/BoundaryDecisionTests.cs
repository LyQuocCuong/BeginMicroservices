using ShopFlow.Coupling;

namespace ShopFlow.Lab01.Tests;

/// <summary>ADR-002 as executable criteria: the proposed map has to earn its place on ShopFlow's own history.</summary>
public sealed class BoundaryDecisionTests
{
    private static readonly string Data = Path.Combine(AppContext.BaseDirectory, "data");
    private static readonly IReadOnlyList<Change> History = GitLog.Parse(File.ReadLines(Path.Combine(Data, "git-log.txt")));

    private static CouplingReport Report(string map) => CouplingReport.Build(History, ServiceMap.Load(Path.Combine(Data, map)));

    [Fact]
    public void Splitting_by_entity_makes_most_changes_a_multi_team_project() =>
        Report("map-by-entity.json").SingleServiceShare.ShouldBeLessThan(0.5);

    [Fact]
    public void The_chosen_map_keeps_nine_changes_out_of_ten_inside_one_service() =>
        Report("map-by-context.json").SingleServiceShare.ShouldBeGreaterThanOrEqualTo(0.9);

    [Fact]
    public void No_two_services_of_the_chosen_map_change_together_habitually() =>
        Report("map-by-context.json").CoChanges.ShouldAllBe(p => p.Strength < 0.15);

    [Fact]
    public void The_chosen_map_did_not_cheat_with_one_service_that_owns_everything() =>
        Report("map-by-context.json").LargestServiceShare.ShouldBeLessThan(0.5);
}
