namespace ShopFlow.Drill;

/// <summary>One order id, and nothing else to start from.</summary>
public static class Finder
{
    public static async Task FindAsync(string order)
    {
        var logs = await Backends.SoonAsync(() => Backends.LogsAsync($"{{service_name=~\".+\"}} | order_id=\"{order}\""), l => l.Count > 0, 10);
        var traces = await Backends.SoonAsync(() => Backends.TracesAsync($"{{ span.order.id = \"{order}\" }}"), t => t.Count > 0, 25);
        Console.WriteLine($"Order {order}: {traces.Count} trace(s), {logs.Count} log lines");
        foreach (var trace in traces)
        {
            var spans = await Backends.SpansAsync(trace);
            if (spans.Count == 0) continue;
            Console.WriteLine($"\n  Trace {trace}: {spans.Count} spans, {spans.Select(s => s.Service).Distinct().Count()} services");
            var start = spans[0].Start;
            foreach (var (span, depth) in Tree(spans))
                Console.WriteLine($"  {(span.Start - start).TotalMilliseconds,7:0} ms {span.Duration.TotalMilliseconds,6:0} ms  {span.Service,-10} {new string(' ', depth * 2)}{span.Name}{(span.Error is { } e ? $"   ERROR {e}" : "")}");
        }
        Console.WriteLine("\n  Log lines:");
        foreach (var line in logs) Console.WriteLine($"  {line.At:HH:mm:ss.fff}  {line.Service,-10} {line.Level,-12} {line.Text}");
        if (logs.LastOrDefault() is { } last) Console.WriteLine($"\n  The last word came from {last.Service}: {last.Text}");
    }

    private static IEnumerable<(Span, int)> Tree(List<Span> spans)
    {
        var known = spans.Select(s => s.Id).ToHashSet();
        var children = spans.ToLookup(s => known.Contains(s.Parent) ? s.Parent : "");
        return Below("", 0);

        IEnumerable<(Span, int)> Below(string parent, int depth) => children[parent].SelectMany(s => Below(s.Id, depth + 1).Prepend((s, depth)));
    }
}
