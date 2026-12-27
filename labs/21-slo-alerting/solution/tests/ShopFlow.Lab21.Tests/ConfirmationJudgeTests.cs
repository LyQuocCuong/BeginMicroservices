using ShopFlow.Ordering;

namespace ShopFlow.Lab21.Tests;

[Collection(OrderingHost.OneAtATime)]
public sealed class ConfirmationJudgeTests(Database databases)
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    private async Task<OrderingHost> HostWithOrdersAsync(int orders)
    {
        var host = new OrderingHost(await databases.NewAsync());
        for (var i = 0; i < orders; i++) await host.Orders.PlaceAsync(new("TEA-01", 1), Ct);
        return host;
    }

    [Fact]
    public async Task An_answer_in_time_is_good()
    {
        await using var host = await HostWithOrdersAsync(1);
        host.Clock.Advance(TimeSpan.FromSeconds(119));
        await host.Orders.AnswerWaitingAsync(Ct);
        await host.Judge.JudgeAsync(Ct);
        (host.Sent("confirmation", "good"), host.Sent("confirmation", "bad")).ShouldBe((1, 0));
    }

    [Fact]
    public async Task An_order_that_never_gets_an_answer_is_bad_once_its_time_is_up()
    {
        await using var host = await HostWithOrdersAsync(1);
        host.Clock.Advance(TimeSpan.FromSeconds(119));
        (await host.Judge.JudgeAsync(Ct)).ShouldBe((0, 0), "there is still a second left");
        host.Clock.Advance(TimeSpan.FromSeconds(1));
        await host.Judge.JudgeAsync(Ct);
        host.Sent("confirmation", "bad").ShouldBe(1);
    }

    [Fact]
    public async Task An_answer_that_comes_too_late_does_not_count_a_second_time()
    {
        await using var host = await HostWithOrdersAsync(1);
        host.Clock.Advance(TimeSpan.FromMinutes(3));
        await host.Judge.JudgeAsync(Ct);
        await host.Orders.AnswerWaitingAsync(Ct);
        await host.Judge.JudgeAsync(Ct);
        (host.Sent("confirmation", "good"), host.Sent("confirmation", "bad")).ShouldBe((0, 1));
    }

    [Fact]
    public async Task Late_is_late_also_when_the_judge_was_asleep()
    {
        await using var host = await HostWithOrdersAsync(1);
        host.Clock.Advance(TimeSpan.FromMinutes(3));
        await host.Orders.AnswerWaitingAsync(Ct);             // the answer is there when the judge looks for the first time
        (await host.Judge.JudgeAsync(Ct)).ShouldBe((0, 1));
    }

    [Fact]
    public async Task Many_judges_count_each_order_once()
    {
        await using var host = await HostWithOrdersAsync(200);
        await host.Orders.AnswerWaitingAsync(Ct);
        var verdicts = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => host.Judge.JudgeAsync(Ct)));
        verdicts.Sum(v => v.Good).ShouldBe(200);
        host.Sent("confirmation", "good").ShouldBe(200);
    }
}
