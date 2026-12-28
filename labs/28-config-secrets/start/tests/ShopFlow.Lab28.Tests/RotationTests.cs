using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using ShopFlow.Database;

namespace ShopFlow.Lab28.Tests;

/// <summary>The account changes while people are working. Nobody may notice.</summary>
public sealed class RotationTests(ShopDatabase shop) : IAsyncLifetime
{
    private readonly string _file = Path.GetTempFileName();
    private Account _first = null!;
    private RotatingDatabase _database = null!;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _first = await shop.Create("ordering");
        Write(_first);
        _database = new(new(shop.Address, _file, "test") { KeepOldFor = TimeSpan.FromMilliseconds(500) }, NullLogger<RotatingDatabase>.Instance);
    }

    [Fact]
    public async Task New_work_uses_the_new_account()
    {
        var second = await shop.Create("ordering");
        Write(second);
        (await _database.Refresh(Ct)).ShouldBeTrue();
        (await Ask("SELECT current_user")).ShouldBe(second.Username);
    }

    [Fact]
    public async Task Nobody_sees_an_error_while_the_account_changes_five_times()
    {
        using var closing = new CancellationTokenSource();
        var customers = Enumerable.Range(0, 20).Select(async _ =>
        {
            var orders = 0;
            for (; !closing.IsCancellationRequested; orders++) await Ask("SELECT count(*) FROM ordering.orders");
            return orders;
        }).ToArray();

        var account = _first;
        for (var i = 0; i < 5; i++)
        {
            var next = await shop.Create("ordering");
            Write(next);
            (await _database.Refresh(Ct)).ShouldBeTrue();
            await Task.Delay(1000, Ct);                        // longer than KeepOldFor: now nobody may need the old one
            await shop.Drop(account);
            account = next;
        }
        await closing.CancelAsync();
        (await Task.WhenAll(customers)).ShouldAllBe(orders => orders > 0);
    }

    [Fact]
    public async Task The_old_account_has_no_connections_left()
    {
        await Ask("SELECT 1");
        (await Connections(_first)).ShouldBe(1);
        Write(await shop.Create("ordering"));
        await _database.Refresh(Ct);
        (await Connections(_first)).ShouldBe(1, "somebody may be using it at this moment");
        await Task.Delay(1500, Ct);
        (await Connections(_first)).ShouldBe(0, "it will be dropped soon, and a pool keeps connections open for minutes");
    }

    [Fact]
    public async Task An_account_that_does_not_work_is_not_used()
    {
        Write(new("somebody", "wrong"));
        await Should.ThrowAsync<Npgsql.PostgresException>(() => _database.Refresh(Ct), "the caller writes a warning and tries again");
        (await Ask("SELECT current_user")).ShouldBe(_first.Username);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{\"username\":\"v-")]
    [InlineData("{\"username\":\"somebody\"}")]
    public async Task A_broken_file_changes_nothing(string content)
    {
        await File.WriteAllTextAsync(_file, content, Ct);
        (await _database.Refresh(Ct)).ShouldBeFalse();
        (await Ask("SELECT current_user")).ShouldBe(_first.Username);
    }

    [Fact]
    public async Task The_same_account_keeps_its_connections()
    {
        await Ask("SELECT 1");
        (await _database.Refresh(Ct)).ShouldBeFalse();
        (await Connections(_first)).ShouldBe(1);
    }

    [Fact]
    public void A_log_never_shows_the_password() => $"{_first}".ShouldNotContain(_first.Password);

    public ValueTask DisposeAsync()
    {
        _database.Dispose();
        File.Delete(_file);
        return ValueTask.CompletedTask;
    }

    private void Write(Account account) => File.WriteAllText(_file, JsonSerializer.Serialize(account, JsonSerializerOptions.Web));
    private async Task<long> Connections(Account account) => (long)(await shop.Admin($"SELECT count(*) FROM pg_stat_activity WHERE usename = '{account.Username}'"))!;

    private async Task<object?> Ask(string sql)
    {
        await using var command = _database.Current.CreateCommand(sql);
        return await command.ExecuteScalarAsync(Ct);
    }
}
