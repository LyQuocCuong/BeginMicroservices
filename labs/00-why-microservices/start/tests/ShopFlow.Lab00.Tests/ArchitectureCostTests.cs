using ShopFlow.SharedDb;
using ShopFlow.Shop;

namespace ShopFlow.Lab00.Tests;

public sealed class ArchitectureCostTests
{
    [Fact]
    public void Four_services_in_series_are_less_available_than_each_of_them()
    {
        var chain = AvailabilityMath.InSeries(0.999, 0.999, 0.999, 0.999);

        chain.ShouldBe(0.996006, tolerance: 0.000001);
        AvailabilityMath.DowntimePerMonth(0.999).TotalMinutes.ShouldBe(43.2, tolerance: 0.1);
        AvailabilityMath.DowntimePerMonth(chain).TotalMinutes.ShouldBe(172.5, tolerance: 0.1);
    }

    [Fact]
    public void A_second_replica_helps_only_against_independent_failures() =>
        AvailabilityMath.Redundant(0.99, replicas: 2).ShouldBe(0.9999, tolerance: 0.000001);

    [Fact]
    public void Shared_database_one_team_renames_a_column_and_three_other_services_go_down()
    {
        using var landscape = new SharedDatabase();
        landscape.CallEveryService().ShouldAllBe(s => s.Works);

        landscape.CatalogTeamRenamesPriceColumn();

        landscape.CallEveryService().Where(s => !s.Works).Select(s => s.Service)
            .ShouldBe(["Checkout", "Inventory", "Reporting"]);
    }

    [Fact]
    public void Database_per_service_the_same_rename_stays_inside_Catalog()
    {
        using var landscape = new DatabasePerService();

        landscape.CatalogTeamRenamesPriceColumn();

        landscape.CallEveryService().ShouldAllBe(s => s.Works);
    }
}
