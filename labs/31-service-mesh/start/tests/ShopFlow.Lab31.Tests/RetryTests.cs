using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;

namespace ShopFlow.Lab31.Tests;

/// <summary>Only one place repeats a call to Payment, and it is the one that knows that this is safe.</summary>
public sealed class RetryTests
{
    private sealed class Payment(Func<int, HttpStatusCode> answers) : HttpMessageHandler
    {
        public ConcurrentQueue<string> Calls { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls.Enqueue($"{request.Method} {request.RequestUri!.AbsolutePath}");
            return Task.FromResult(new HttpResponseMessage(answers(Calls.Count)));
        }
    }

    private static async Task<HttpStatusCode> PlaceOrder(Payment payment)
    {
        await using var shop = new WebApplicationFactory<Program>().WithWebHostBuilder(host => host.ConfigureServices(services =>
            services.ConfigureAll<HttpClientFactoryOptions>(options => options.HttpMessageHandlerBuilderActions.Add(builder => builder.PrimaryHandler = payment))));
        var answer = await shop.CreateClient().PostAsJsonAsync("/orders", new { customer = "c1", card = "4111111111111111", amount = 10 }, TestContext.Current.CancellationToken);
        return answer.StatusCode;
    }

    [Fact]
    public async Task A_short_problem_is_repeated_with_the_same_id()
    {
        var payment = new Payment(call => call < 3 ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.NoContent);
        (await PlaceOrder(payment)).ShouldBe(HttpStatusCode.Created);
        payment.Calls.Count.ShouldBe(3);
        payment.Calls.Distinct().Count().ShouldBe(1, "the same id, so the customer pays once");
    }

    [Fact]
    public async Task A_long_problem_costs_payment_three_calls_and_no_more()
    {
        var payment = new Payment(_ => HttpStatusCode.ServiceUnavailable);
        (await PlaceOrder(payment)).ShouldBe(HttpStatusCode.ServiceUnavailable);
        payment.Calls.Count.ShouldBe(3);
    }

    [Fact]
    public void The_mesh_does_not_repeat_it_again()
    {
        foreach (var file in new[] { "apps.yaml", "mesh.yaml", "access.yaml", "gateway.yaml" })
            foreach (var document in Node.Read(Lab.File($"k8s/{file}")).Where(d => d["kind"].Text is "VirtualService" or "HTTPRoute"))
                foreach (var rule in document["spec"]["http"].Items.Concat(document["spec"]["rules"].Items))
                    (rule["retries"].Exists || rule["retry"].Exists).ShouldBeFalse($"{file}: 3 calls of Ordering times 3 of the mesh are 9");
    }
}
