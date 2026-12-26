using System.Net;
using Microsoft.Extensions.Time.Testing;
using ShopFlow.Ordering;

namespace ShopFlow.Lab17.Tests;

/// <summary>TODO 2: Ordering asks OpenFGA, and brings along what only Ordering knows.</summary>
public sealed class T2_CheckTests(LabFixture lab)
{
    [Theory]
    [InlineData("ha", Requests.Hanoi, HttpStatusCode.OK)]
    [InlineData("ha", Requests.Saigon, HttpStatusCode.NotFound)]        // the ticket
    [InlineData("son", Requests.Saigon, HttpStatusCode.OK)]
    [InlineData("phuong", Requests.Hanoi, HttpStatusCode.OK)]
    [InlineData("phuong", Requests.Saigon, HttpStatusCode.NotFound)]
    [InlineData("quan", Requests.Saigon, HttpStatusCode.OK)]
    [InlineData("dai", Requests.ThanhCong, HttpStatusCode.OK)]
    [InlineData("dai", Requests.Saigon, HttpStatusCode.NotFound)]       // same warehouse, but not bought by this dealer
    [InlineData("stranger", Requests.Hanoi, HttpStatusCode.NotFound)]
    public async Task Who_sees_an_order(string user, long order, HttpStatusCode expected) => (await lab.Ordering.SeeAsync(user, order)).ShouldBe(expected);

    [Theory]
    [InlineData("ha", 20, HttpStatusCode.NoContent)]
    [InlineData("minh", 20, HttpStatusCode.Forbidden)]                  // may look: an honest no
    [InlineData("son", 20, HttpStatusCode.NotFound)]                    // may not even know that it exists
    [InlineData("dai", Requests.ThanhCong, HttpStatusCode.Forbidden)]
    [InlineData("thu", Requests.ThanhCong, HttpStatusCode.NoContent)]
    public async Task Who_cancels_an_order(string user, long order, HttpStatusCode expected) => (await lab.Ordering.CancelAsync(user, order)).ShouldBe(expected);

    [Fact]
    public async Task Somebody_who_stands_in_is_out_when_the_time_is_up()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var ordering = lab.Start<OrderBook>("ordering", clock);
        await lab.GiveAsync("standin", "staff", "warehouse:hanoi", until: clock.GetUtcNow().AddHours(8));

        (await ordering.SeeAsync("standin", Requests.Hanoi)).ShouldBe(HttpStatusCode.OK);
        clock.Advance(TimeSpan.FromHours(8));
        (await ordering.SeeAsync("standin", Requests.Hanoi + 5)).ShouldBe(HttpStatusCode.NotFound);
    }
}
