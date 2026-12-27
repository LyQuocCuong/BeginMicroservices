using System.Diagnostics.Metrics;

namespace ShopFlow.Ordering;

/// <summary>One counter for every promise: how many events there were, and how many of them were good.</summary>
public sealed class SliCounter
{
    public const string MeterName = "ShopFlow";
    private readonly Counter<long> _events;

    public SliCounter(IMeterFactory meters)
    {
        _events = meters.Create(MeterName).CreateCounter<long>("shopflow.sli.events", description: "Events that count for an SLO");

        // Prometheus sees growth only between two values. A series that is born with the value 50 has not grown, so the first
        // 50 errors would be invisible. That is why every series must be there with a zero, long before the first error.
        foreach (var slo in new[] { "checkout", "confirmation" })
        {
            Count(slo, good: true, 0);
            Count(slo, good: false, 0);
        }
    }

    public void Count(string slo, bool good, long events = 1) => _events.Add(events, new("slo", slo), new("result", good ? "good" : "bad"));
}
