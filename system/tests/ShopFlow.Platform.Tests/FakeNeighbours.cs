using System.Collections.Concurrent;
using ShopFlow.ServiceDefaults;

namespace ShopFlow.Platform.Tests;

/// <summary>Stands where the network would be, below every handler of the real client. Remembers what was sent.</summary>
public sealed class FakeNeighbours(Func<Uri, HttpResponseMessage> answer) : HttpMessageHandler
{
    public ConcurrentQueue<(Uri Address, long BudgetMs, string? Token)> Requests { get; } = new();

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Requests.Enqueue((request.RequestUri!, long.Parse(request.Headers.GetValues(RequestBudget.Header).Single()), request.Headers.Authorization?.Parameter));
        return Task.FromResult(answer(request.RequestUri!));
    }
}
