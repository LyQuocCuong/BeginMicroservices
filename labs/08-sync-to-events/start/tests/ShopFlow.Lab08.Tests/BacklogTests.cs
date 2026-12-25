using Npgsql;
using ShopFlow.Messaging;
using ShopFlow.Services;

namespace ShopFlow.Lab08.Tests;

/// <summary>
/// Payment is slower than checkout. Above 1,000 messages in memory Wolverine closes the channel until it has caught up
/// (back pressure), and a deployment closes it too. Both happen while messages are on their way.
/// </summary>
public sealed class BacklogTests(Containers containers) : ShopTest(containers)
{
    private const int Backlog = 3_000;
    protected override string[] Services => ["payment"];

    [Fact]
    public async Task A_slow_consumer_that_pauses_and_restarts_neither_loses_nor_repeats_an_order()
    {
        SimulatedDelay.Scale = 1;
        try
        {
            await using var channel = await BrokerAsync();
            for (var i = 0; i < Backlog; i++) await PublishOrderAsync(channel, Guid.NewGuid(), Guid.NewGuid());

            // Too much to do: Payment stops listening by itself ...
            await EventuallyAsync(async () => (await channel.QueueDeclarePassiveAsync("payment.orders", Ct)).ConsumerCount.ShouldBe(0u));
            await EventuallyAsync(async () => (await channel.QueueDeclarePassiveAsync("payment.orders", Ct)).ConsumerCount.ShouldBe(1u));
            // ... and is stopped in the middle of the work.
            (await From<Journal>("payment").StatsAsync()).Orders.ShouldBeLessThan(Backlog);
            await StopAsync("payment");
            await StartAsync("payment");

            await EventuallyAsync(async () => (await From<Journal>("payment").StatsAsync()).Orders.ShouldBe(Backlog));
            (await From<Journal>("payment").StatsAsync()).Rows.ShouldBe(Backlog);
            (await From<NpgsqlDataSource>("payment").ScalarAsync<long>("SELECT count(*) FROM wolverine.wolverine_dead_letters")).ShouldBe(0);
        }
        finally { SimulatedDelay.Scale = 0; }
    }
}
