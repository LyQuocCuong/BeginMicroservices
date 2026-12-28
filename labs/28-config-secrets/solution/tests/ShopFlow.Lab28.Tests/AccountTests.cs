using Npgsql;

namespace ShopFlow.Lab28.Tests;

/// <summary>What is an account worth to a thief? These tests run the SQL of openbao/ against a real database.</summary>
public sealed class AccountTests(ShopDatabase shop)
{
    [Fact]
    public async Task Each_service_can_do_its_work()
    {
        var ordering = await shop.Create("ordering");
        await shop.As(ordering, "INSERT INTO ordering.orders (id, product, email) VALUES (gen_random_uuid(), 'tea cup', 'an@example.com')");
        ((long)(await shop.As(ordering, "SELECT count(*) FROM ordering.orders"))!).ShouldBeGreaterThan(0);
        (await shop.As(await shop.Create("catalog"), "SELECT count(*) FROM catalog.products")).ShouldBe(2L);
    }

    [Theory]
    [InlineData("ordering", "SELECT * FROM catalog.products")]
    [InlineData("catalog", "SELECT email FROM ordering.orders")]
    [InlineData("ordering", "DELETE FROM ordering.orders")]
    [InlineData("ordering", "CREATE ROLE thief LOGIN")]
    public async Task And_nothing_else(string service, string sql)
    {
        var account = await shop.Create(service);
        (await Should.ThrowAsync<PostgresException>(() => shop.As(account, sql))).SqlState.ShouldBe(PostgresErrorCodes.InsufficientPrivilege);
    }

    [Theory]
    [InlineData("ordering")]
    [InlineData("catalog")]
    public async Task The_database_itself_ends_the_account(string service)
    {
        var account = await shop.Create(service);
        (await shop.Admin($"SELECT rolvaliduntil FROM pg_roles WHERE rolname = '{account.Username}'")).ShouldBeOfType<DateTime>("OpenBao may be out of order when the time has come");
    }

    [Fact]
    public async Task Whoever_is_connected_when_the_account_is_dropped_has_to_leave()
    {
        var stolen = await shop.Create("ordering");
        await using var thief = new NpgsqlConnection(shop.Login(stolen) + ";Pooling=false");
        await thief.OpenAsync(TestContext.Current.CancellationToken);
        await shop.Drop(stolen);
        await using var command = new NpgsqlCommand("SELECT 1", thief);
        await Should.ThrowAsync<NpgsqlException>(() => command.ExecuteScalarAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task OpenBao_is_no_superuser() => (await shop.Admin("SELECT rolsuper FROM pg_roles WHERE rolname = 'openbao'")).ShouldBe(false);
}
