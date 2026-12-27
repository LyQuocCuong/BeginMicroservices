using Microsoft.Extensions.Configuration;
using Npgsql;
using ShopFlow.ServiceDefaults;

namespace ShopFlow.Platform.Tests;

/// <summary>All pools of all services together must fit on one server (Lab 22).</summary>
public sealed class ConnectionPoolTests
{
    private const string Aspire = "Host=localhost;Port=5432;Username=postgres;Password=x;Database=ordering";

    private static NpgsqlConnectionStringBuilder Pool(string connectionString) => new(ServiceDatabaseExtensions.DatabaseConnection(
        new ConfigurationBuilder().AddInMemoryCollection([new("ConnectionStrings:database", connectionString)]).Build(), "requests"));

    [Fact]
    public void A_pool_is_small_unless_somebody_asks_for_more()
    {
        Pool(Aspire).MaxPoolSize.ShouldBe(ServiceDatabaseExtensions.DefaultPoolSize);
        Pool($"{Aspire};Maximum Pool Size=40").MaxPoolSize.ShouldBe(40);
        Pool($"{Aspire};MaxPoolSize=40").MaxPoolSize.ShouldBe(40);
        Pool($"{Aspire};Maximum Pool Size=100").MaxPoolSize.ShouldBe(100);   // the default of Npgsql, but somebody wrote it down
    }

    [Fact]
    public void All_pools_of_the_system_fit_on_the_server_of_the_AppHost()
    {
        const int onTheServer = 300, forTheAdministrator = 3;
        var services = ServiceHosts.WithDatabase.Count - 1;   // order-history has MongoDB
        (services * 2 * ServiceDatabaseExtensions.DefaultPoolSize).ShouldBeLessThanOrEqualTo(onTheServer - forTheAdministrator);
    }
}
