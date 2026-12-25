using System.Text;
using Npgsql;
using RabbitMQ.Client;
using ShopFlow.Messaging;
using ShopFlow.Ordering;

namespace ShopFlow.Lab08.Tests;

/// <summary>The outbox alone, without the checkout: rows and events commit together or not at all.</summary>
public sealed class OutboxTests(Containers containers) : ShopTest(containers)
{
    protected override string[] Services => ["ordering"];

    [Fact]
    public async Task Work_that_fails_after_publishing_sends_nothing()
    {
        await using var broker = await BrokerAsync();
        var queue = (await broker.QueueDeclareAsync(cancellationToken: Ct)).QueueName;
        await broker.QueueBindAsync(queue, "shopflow.orders", "order.cancelled", cancellationToken: Ct);
        var (failed, good) = (Guid.NewGuid(), Guid.NewGuid());
        var outbox = From<Outbox>("ordering");

        await Should.ThrowAsync<TimeoutException>(() => outbox.CommitAsync(async (_, bus) =>
        {
            await bus.PublishAsync(new OrderCancelled(failed, "never committed"));
            throw new TimeoutException("the database went away");
        }, Ct));
        await outbox.CommitAsync(async (_, bus) => await bus.PublishAsync(new OrderCancelled(good, "committed")), Ct);

        BasicGetResult? first = null;
        await EventuallyAsync(async () => (first = await broker.BasicGetAsync(queue, autoAck: true, Ct)).ShouldNotBeNull());
        Encoding.UTF8.GetString(first!.Body.Span).ShouldContain(good.ToString());   // the ghost event would have come first
    }

    [Fact]
    public async Task When_the_commit_is_done_the_event_is_in_the_same_database()
    {
        var outbox = From<Outbox>("ordering");
        outbox.DieAfterCommit = true;

        await outbox.CommitAsync(async (_, bus) => await bus.PublishAsync(new OrderCancelled(Guid.NewGuid(), "stored")), Ct);

        (await From<NpgsqlDataSource>("ordering").ScalarAsync<long>("SELECT count(*) FROM wolverine.wolverine_outgoing_envelopes")).ShouldBe(1);
    }
}
