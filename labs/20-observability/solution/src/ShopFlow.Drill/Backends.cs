using System.Net.Http.Json;
using System.Text.Json;

namespace ShopFlow.Drill;

public sealed record Span(string Trace, string Id, string Parent, string Service, string Name, DateTime Start, TimeSpan Duration, string? Error);
public sealed record LogLine(DateTime At, string Service, string Level, string Text, string? Trace);

/// <summary>What Grafana does for you: the same questions, asked over the HTTP APIs of the three stores.</summary>
public static class Backends
{
    private const string Prometheus = "http://localhost:22090", Loki = "http://localhost:22031", Tempo = "http://localhost:22032", Collector = "http://localhost:22088/metrics";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };

    /// <summary>The first value of a PromQL query, or null when there is no such series.</summary>
    public static async Task<double?> MetricAsync(string query)
    {
        var result = (await GetAsync($"{Prometheus}/api/v1/query?query={Uri.EscapeDataString(query)}")).GetProperty("data").GetProperty("result");
        return result.GetArrayLength() == 0 ? null : double.Parse(result[0].GetProperty("value")[1].GetString()!, System.Globalization.CultureInfo.InvariantCulture);
    }

    public static async Task<List<LogLine>> LogsAsync(string query)
    {
        var streams = (await GetAsync($"{Loki}/loki/api/v1/query_range?limit=1000&since=1h&query={Uri.EscapeDataString(query)}")).GetProperty("data").GetProperty("result");
        return [.. from stream in streams.EnumerateArray()
                   let labels = stream.GetProperty("stream")
                   from value in stream.GetProperty("values").EnumerateArray()
                   let at = DateTime.UnixEpoch.AddTicks(long.Parse(value[0].GetString()!) / 100)
                   orderby at
                   select new LogLine(at, Text(labels, "service_name")!, Text(labels, "severity_text") ?? "", $"{value[1].GetString()} {Text(labels, "exception_message")}".TrimEnd(), Text(labels, "trace_id"))];
    }

    public static async Task<List<string>> TracesAsync(string traceQl)
    {
        var found = await GetAsync($"{Tempo}/api/search?limit=1000&q={Uri.EscapeDataString(traceQl)}");
        return [.. found.GetProperty("traces").EnumerateArray().Select(t => t.GetProperty("traceID").GetString()!)];
    }

    public static async Task<List<Span>> SpansAsync(string trace)
    {
        var answer = await GetAsync($"{Tempo}/api/v2/traces/{trace}");
        if (!answer.TryGetProperty("trace", out var found) || !found.TryGetProperty("resourceSpans", out var resources)) return [];
        return [.. from resource in resources.EnumerateArray()
                   let service = resource.GetProperty("resource").GetProperty("attributes").EnumerateArray()
                       .First(a => a.GetProperty("key").GetString() == "service.name").GetProperty("value").GetProperty("stringValue").GetString()!
                   from scope in resource.GetProperty("scopeSpans").EnumerateArray()
                   from span in scope.GetProperty("spans").EnumerateArray()
                   let start = Time(span, "startTimeUnixNano")
                   let error = span.TryGetProperty("status", out var status) && Text(status, "code") == "STATUS_CODE_ERROR" ? Text(status, "message") ?? "error" : null
                   orderby start
                   select new Span(trace, Text(span, "spanId")!, Text(span, "parentSpanId") ?? "", service, Text(span, "name")!, start, Time(span, "endTimeUnixNano") - start, error)];
    }

    /// <summary>The Collector counts what it gets and what it passes on.</summary>
    public static async Task<double> CollectorAsync(string metric, string label = "") =>
        (await Http.GetStringAsync(Collector)).Split('\n').Where(l => l.StartsWith(metric, StringComparison.Ordinal) && l.Contains(label))
            .Sum(l => double.Parse(l[(l.LastIndexOf(' ') + 1)..], System.Globalization.CultureInfo.InvariantCulture));

    public static async Task<T> SoonAsync<T>(Func<Task<T>> ask, Func<T, bool> good, int seconds = 60)
    {
        for (var tries = seconds * 2; ; tries--)
        {
            var answer = await ask();
            if (good(answer) || tries == 0) return answer;
            await Task.Delay(500);
        }
    }

    private static async Task<JsonElement> GetAsync(string url) => await Http.GetFromJsonAsync<JsonElement>(url);
    private static string? Text(JsonElement parent, string name) => parent.TryGetProperty(name, out var value) ? value.GetString() : null;
    private static DateTime Time(JsonElement span, string name) => DateTime.UnixEpoch.AddTicks(long.Parse(span.GetProperty(name).GetString()!) / 100);
}
