namespace ShopFlow.GameDay;

/// <summary>One customer: when did they ask (seconds since the start), did they get an order, and how long did it take?</summary>
public readonly record struct Customer(double At, bool Accepted, double Milliseconds);

public sealed record Finding(int Customers, double Accepted, double P99, bool Holds)
{
    public override string ToString() => FormattableString.Invariant($"{Accepted:P1} accepted, p99 {P99:0} ms");
}

/// <summary>What "the shop works" means, in numbers that a customer would understand. CPU and the number of pods are not among them.</summary>
public sealed record SteadyState(double MinAccepted = 0.99, double MaxP99 = 1000)
{
    public Finding Check(IReadOnlyCollection<Customer> customers)
    {
        // Nobody asked: then nobody can say that the shop works.
        if (customers.Count == 0) return new(0, 0, 0, false);
        var accepted = customers.Count(c => c.Accepted) / (double)customers.Count;
        var times = customers.Select(c => c.Milliseconds).Order().ToArray();
        var p99 = times[(int)Math.Ceiling(times.Length * 0.99) - 1];
        return new(customers.Count, accepted, p99, accepted >= MinAccepted && p99 <= MaxP99);
    }
}

/// <summary>An experiment should hurt as few customers as possible. Once it is clear that the shop does not hold, going on teaches nothing.</summary>
public sealed record StopButton(double MinAccepted = 0.5, int Seconds = 3)
{
    public bool ShouldStop(IReadOnlyCollection<Customer> customers, double chaosStarted, double now)
    {
        // Only full seconds under chaos count. One bad moment is no reason, and the time before the chaos neither.
        if (now - chaosStarted < Seconds) return false;
        var last = customers.Where(c => c.At >= now - Seconds).ToArray();
        return last.Length > 0 && last.Count(c => c.Accepted) < MinAccepted * last.Length;
    }
}

public static class Recovery
{
    /// <summary>Seconds from the end of the chaos until the shop is steady again, and stays so for three seconds. Null: not in the time that we looked.</summary>
    public static int? Seconds(SteadyState steady, IReadOnlyCollection<Customer> customers, double chaosEnded, double end)
    {
        for (var second = 0; chaosEnded + second + 3 <= end; second++)
            if (Enumerable.Range(second, 3).All(s => steady.Check([.. customers.Where(c => c.At >= chaosEnded + s && c.At < chaosEnded + s + 1)]).Holds))
                return second;
        return null;
    }
}
