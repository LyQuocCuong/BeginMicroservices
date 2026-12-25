using Npgsql;
using ShopFlow.Messaging;
using ShopFlow.Services;

namespace ShopFlow.Lab08.Tests;

/// <summary>At least once means: sometimes twice. The messages are put on the exchange by hand, Ordering is not involved.</summary>
public sealed class DuplicateTests(Containers containers) : ShopTest(containers)
{
    protected override string[] Services => ["loyalty"];

    [Fact]
    public async Task The_same_message_delivered_twice_counts_once()
    {
        var (order, message) = (Guid.NewGuid(), Guid.NewGuid());
        await PublishOrderAsync(order, message);
        await EventuallyAsync(async () => (await RowsAsync("loyalty", order)).ShouldBe(1));

        await PublishOrderAsync(order, message);
        await PublishOrderAsync(order, message);
        await EverythingHandledAsync();

        (await RowsAsync("loyalty", order)).ShouldBe(1);
    }

    /// <summary>
    /// A producer that publishes the event again, or a replay after Wolverine forgot the id (5 minutes by default):
    /// the inbox sees a new message. Only the business key knows better.
    /// </summary>
    [Fact]
    public async Task The_same_order_in_a_new_message_counts_once_too()
    {
        var order = Guid.NewGuid();
        await PublishOrderAsync(order, Guid.NewGuid());
        await EventuallyAsync(async () => (await RowsAsync("loyalty", order)).ShouldBe(1));

        await PublishOrderAsync(order, Guid.NewGuid());
        await EverythingHandledAsync();

        (await RowsAsync("loyalty", order)).ShouldBe(1);
    }

    /// <summary>Ten copies at the same moment: "look, then insert" is not enough, the PRIMARY KEY decides.</summary>
    [Fact]
    public async Task Ten_copies_at_once_count_once()
    {
        var order = Guid.NewGuid();
        await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => From<OrderWork>("loyalty").DoAsync(Placed(order), Ct)));

        (await RowsAsync("loyalty", order)).ShouldBe(1);
    }

    /// <summary>A last, different order goes through the same queue; when it is done and nothing is open, so are the duplicates.</summary>
    private async Task EverythingHandledAsync()
    {
        var last = Guid.NewGuid();
        await PublishOrderAsync(last, Guid.NewGuid());
        await EventuallyAsync(async () =>
        {
            (await RowsAsync("loyalty", last)).ShouldBe(1);
            (await From<NpgsqlDataSource>("loyalty").ScalarAsync<long>(
                "SELECT count(*) FROM wolverine.wolverine_incoming_envelopes WHERE status <> 'Handled'")).ShouldBe(0);
        });
    }
}
