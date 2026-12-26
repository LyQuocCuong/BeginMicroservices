using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;
using ShopFlow.ServiceDefaults;

namespace ShopFlow.Platform.Tests;

/// <summary>Stands where the network would be, below every handler of the real client. Remembers what was sent.</summary>
public sealed class FakeNeighbours(Func<Uri, HttpResponseMessage> answer) : HttpMessageHandler
{
    public ConcurrentQueue<(Uri Address, long BudgetMs)> Requests { get; } = new();

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Requests.Enqueue((request.RequestUri!, long.Parse(request.Headers.GetValues(RequestBudget.Header).Single())));
        return Task.FromResult(answer(request.RequestUri!));
    }
}

public static class FakeNetworkExtensions
{
    public static void ReplaceNetwork(this IServiceCollection services, HttpMessageHandler network) =>
        services.ConfigureAll<HttpClientFactoryOptions>(options =>
            options.HttpMessageHandlerBuilderActions.Add(handler => handler.PrimaryHandler = network));
}
