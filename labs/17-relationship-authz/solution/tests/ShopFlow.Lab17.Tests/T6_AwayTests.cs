using System.Net;
using Microsoft.Extensions.Time.Testing;
using ShopFlow.Ordering;
using ShopFlow.Staff;
using Microsoft.Extensions.DependencyInjection;
using ShopFlow.Access;

namespace ShopFlow.Lab17.Tests;

/// <summary>TODO 6: OpenFGA does not answer. That is neither a yes nor a no.</summary>
public sealed class T6_AwayTests(LabFixture lab)
{
    private readonly FakeTimeProvider _clock = new(DateTimeOffset.UtcNow);
    private readonly Line _line = new();

    [Fact]
    public async Task Known_answers_help_out_for_looking_and_for_nothing_else()
    {
        var ordering = lab.Start<OrderBook>("ordering", _clock, _line);
        (await ordering.SeeAsync("ha", 60)).ShouldBe(HttpStatusCode.OK);
        (await ordering.SeeAsync("son", 60)).ShouldBe(HttpStatusCode.NotFound);

        _line.Cut = true;
        _clock.Advance(TimeSpan.FromMinutes(2));

        (await ordering.SeeAsync("ha", 60)).ShouldBe(HttpStatusCode.OK);
        (await ordering.SeeAsync("son", 60)).ShouldBe(HttpStatusCode.NotFound);             // a known no stays a no
        (await ordering.SeeAsync("ha", 65)).ShouldBe(HttpStatusCode.ServiceUnavailable);    // never asked before
        (await ordering.CancelAsync("ha", 60)).ShouldBe(HttpStatusCode.ServiceUnavailable);

        _clock.Advance(TimeSpan.FromMinutes(3));
        (await ordering.SeeAsync("ha", 60)).ShouldBe(HttpStatusCode.ServiceUnavailable);    // too old to be believed

        _line.Cut = false;
        (await ordering.SeeAsync("ha", 60)).ShouldBe(HttpStatusCode.OK);
        (await ordering.CancelAsync("ha", 60)).ShouldBe(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task A_503_says_when_to_come_back()
    {
        _line.Cut = true;
        var answer = await lab.Start<OrderBook>("ordering", _clock, _line).As("ha").GetAsync("/orders", TestContext.Current.CancellationToken);
        answer.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        answer.Headers.RetryAfter.ShouldNotBeNull();
    }

    [Fact]
    public async Task A_bug_in_the_question_is_not_an_outage()
    {
        // Otherwise a typing error in the name of a permission would live on for five minutes from old answers.
        var decisions = lab.Start<OrderBook>("ordering", _clock, _line).Services.GetRequiredService<Decisions>();
        var error = await Should.ThrowAsync<Exception>(() => decisions.CanAsync("user:ha", "can_veiw", "warehouse:hanoi", Freshness.Recent, TestContext.Current.CancellationToken));
        error.ShouldNotBeOfType<AccessUnavailableException>();
        error.ShouldNotBeOfType<NotImplementedException>();
    }

    [Fact]
    public async Task Changes_wait_and_arrive_later()
    {
        var staff = lab.Start<StaffBook>("staff", line: _line);
        var sync = staff.Services.GetRequiredService<RelationSync>();
        (await lab.GrantAsync("quan", "patient", "manager", "warehouse:hanoi")).ShouldBe(HttpStatusCode.Accepted);
        _line.Cut = true;
        await Should.ThrowAsync<AccessUnavailableException>(() => sync.RunOnceAsync(TestContext.Current.CancellationToken));
        (await sync.StateAsync(TestContext.Current.CancellationToken)).Waiting.ShouldBeGreaterThan(0);

        _line.Cut = false;
        while (await sync.RunOnceAsync(TestContext.Current.CancellationToken) > 0) { }
        (await lab.Ordering.CancelAsync("patient", 70)).ShouldBe(HttpStatusCode.NoContent);
    }
}
