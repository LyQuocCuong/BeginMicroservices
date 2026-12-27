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

        // TODO Lab 21 (2): Prometheus sees growth only between two values. A series that is born with the value 50 has not grown,
        // so the first 50 errors are invisible. Let all four series (checkout and confirmation, good and bad) start with a zero.
        // Then look at Program.cs: does anybody listen at that moment?
    }

    public void Count(string slo, bool good, long events = 1) => _events.Add(events, new("slo", slo), new("result", good ? "good" : "bad"));
}
