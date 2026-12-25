using System.Collections.Concurrent;
using System.Diagnostics;

namespace ShopFlow.LoadTest;

public sealed record Answer(int Gateway, int Status, double Ms, bool Partial);

/// <summary>
/// Sends requests at a fixed rate and does not wait for the answers, like real callers do. A tool that waits would slow
/// down together with the system and hide the problem. The gateways take turns, as behind a round-robin load balancer.
/// </summary>
public static class Load
{
    private static readonly HttpClient Http = new(new SocketsHttpHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(30) };

    public static async Task<Answer[]> RunAsync(string[] gateways, string path, string? apiKey, int perSecond, double seconds)
    {
        var answers = new ConcurrentBag<Answer>();
        var running = new List<Task>();
        var clock = Stopwatch.StartNew();
        var total = (int)(perSecond * seconds);
        for (var sent = 0; sent < total;)
        {
            var due = Math.Min(total, (int)(clock.Elapsed.TotalSeconds * perSecond) + 1);
            for (; sent < due; sent++) running.Add(SendAsync(gateways, sent, path, apiKey, answers));
            await Task.Delay(1);
        }
        await Task.WhenAll(running);
        return [.. answers];
    }

    public static async Task PostAsync(string url) => (await Http.PostAsync(url, null)).EnsureSuccessStatusCode();

    private static async Task SendAsync(string[] gateways, int number, string path, string? apiKey, ConcurrentBag<Answer> answers)
    {
        var gateway = number % gateways.Length;
        using var request = new HttpRequestMessage(HttpMethod.Get, gateways[gateway] + path.Replace("{id}", $"{number % 1000 + 1}"));
        if (apiKey is not null) request.Headers.Add("X-Api-Key", apiKey);
        var started = Stopwatch.GetTimestamp();
        var (status, partial) = (0, false);
        try
        {
            using var response = await Http.SendAsync(request);
            status = (int)response.StatusCode;
            partial = (await response.Content.ReadAsStringAsync()).Contains("\"isComplete\":false");
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException) { }   // status 0: no answer at all
        answers.Add(new(gateway, status, Stopwatch.GetElapsedTime(started).TotalMilliseconds, partial));
    }
}
