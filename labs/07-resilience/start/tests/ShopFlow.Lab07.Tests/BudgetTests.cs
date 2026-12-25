using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using ShopFlow.Resilience;

namespace ShopFlow.Lab07.Tests;

public sealed class BudgetTests
{
    private readonly FakeTimeProvider _time = new();

    [Theory]
    [InlineData("700", 700)]      // the caller has less time than we would allow
    [InlineData("90000", 2000)]   // the caller is generous: our own maximum still counts
    [InlineData(null, 2000)]
    [InlineData("soon", 2000)]
    [InlineData("-5", 0)]
    public void A_service_grants_the_smaller_of_the_two_limits(string? header, int expectedMs) =>
        RequestBudget.Accept(header, TimeSpan.FromSeconds(2)).ShouldBe(TimeSpan.FromMilliseconds(expectedMs));

    [Fact]
    public void Remaining_time_shrinks_and_never_becomes_negative()
    {
        var budget = RequestBudget.Start(TimeSpan.FromSeconds(2), _time);

        _time.Advance(TimeSpan.FromMilliseconds(1500));
        budget.Remaining.ShouldBe(TimeSpan.FromMilliseconds(500));
        _time.Advance(TimeSpan.FromSeconds(5));
        budget.Remaining.ShouldBe(TimeSpan.Zero);
    }

    [Fact]
    public async Task Each_attempt_tells_the_next_service_how_much_time_is_left()
    {
        var sent = new List<string>();
        using var client = new HttpMessageInvoker(new BudgetHandler(TimeSpan.FromSeconds(1))
        {
            InnerHandler = new StubHandler((request, _) =>
            {
                sent.Add(request.Headers.GetValues(RequestBudget.Header).Single());
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
            }),
        });
        RequestBudget.Start(TimeSpan.FromMilliseconds(2500), _time);
        using var request = new HttpRequestMessage(HttpMethod.Get, "http://payment/");

        await client.SendAsync(request, TestContext.Current.CancellationToken);
        _time.Advance(TimeSpan.FromMilliseconds(1800));
        await client.SendAsync(request, TestContext.Current.CancellationToken);

        sent.ShouldBe(["1000", "700"]);   // first: the attempt timeout; then: what remains of 2500 ms
    }

    [Fact]
    public async Task When_the_budget_is_spent_the_work_is_cancelled_and_the_answer_is_504()
    {
        var started = new TaskCompletionSource();
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddSingleton<TimeProvider>(_time);
        await using var app = builder.Build();
        app.UseRequestBudget(TimeSpan.FromSeconds(10));
        app.MapGet("/", async (CancellationToken ct) => { started.SetResult(); await Task.Delay(Timeout.Infinite, ct); });
        await app.StartAsync(TestContext.Current.CancellationToken);
        using var http = new HttpClient();
        http.DefaultRequestHeaders.Add(RequestBudget.Header, "700");

        var answer = http.GetAsync(app.Urls.Single(), TestContext.Current.CancellationToken);
        await started.Task;
        _time.Advance(TimeSpan.FromMilliseconds(701));

        (await answer.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.GatewayTimeout);
    }
}

public sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> answer) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => answer(request, ct);
}
