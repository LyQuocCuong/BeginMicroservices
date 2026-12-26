using System.Net;
using Microsoft.Extensions.DependencyInjection;

namespace ShopFlow.Lab17.Tests;

/// <summary>Green from the start: the surroundings work.</summary>
public sealed class InfrastructureTests(LabFixture lab)
{
    [Fact]
    public async Task Without_a_name_nobody_gets_in()
    {
        (await lab.Ordering.CreateClient().GetAsync("/orders", TestContext.Current.CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await lab.Staff.CreateClient().PostAsync("/assignments", null, TestContext.Current.CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Theory]
    [InlineData("*")]          // user:* would be everybody
    [InlineData("ha#x")]
    [InlineData("x:ha")]
    public async Task A_name_that_means_something_to_OpenFGA_is_no_name(string name) =>
        (await lab.Ordering.As(name).GetAsync("/orders", TestContext.Current.CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

    [Fact]
    public async Task An_order_that_does_not_exist_is_not_found() => (await lab.Ordering.SeeAsync("quan", 999_999_999)).ShouldBe(HttpStatusCode.NotFound);

    [Fact]
    public async Task The_model_is_valid() => (await LabFixture.FgaAsync("model", "validate", "--file", "/model/model.fga")).Output.ShouldContain("\"is_valid\":true");

    [Fact]
    public async Task Everything_in_the_outbox_has_been_sent()
    {
        await lab.SyncAsync();
        await using var waiting = lab.Staff.Services.GetRequiredService<Npgsql.NpgsqlDataSource>().CreateCommand("select count(*) from outbox where sent_at is null");
        (await waiting.ExecuteScalarAsync(TestContext.Current.CancellationToken)).ShouldBe(0L);
    }
}
