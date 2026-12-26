using ShopFlow.Fulfilment;
using Temporalio.Testing;

namespace ShopFlow.Lab15.Tests;

public sealed class T2_HeartbeatTests(LabFixture lab) : FulfilmentTest(lab)
{
    [Fact]
    public async Task Booking_shows_that_it_is_alive_while_the_carrier_thinks()
    {
        Books.CarrierTakes = TimeSpan.FromSeconds(1);
        var beats = 0;
        var tracking = await new ActivityEnvironment { Heartbeater = _ => beats++ }.RunAsync(() => new FulfilmentActivities(Shop).BookShipmentAsync("A"));
        tracking.ShouldBe("SHIP-A");
        beats.ShouldBeGreaterThan(2);
    }

    [Fact]
    public async Task Booking_stops_when_it_is_cancelled()
    {
        Books.CarrierTakes = TimeSpan.FromHours(1);
        ActivityEnvironment environment = null!;
        environment = new() { Heartbeater = _ => environment.Cancel() };
        await Should.ThrowAsync<OperationCanceledException>(() => environment.RunAsync(() => new FulfilmentActivities(Shop).BookShipmentAsync("B")).WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
    }
}
