using System.Text.Json;
using ShopFlow.Capacity;

namespace ShopFlow.Drill;

public static class Plan
{
    public static void Print(double[] peaks)
    {
        if (!File.Exists(LoadTest.File)) throw new InvalidOperationException("Nothing measured yet. First: dotnet run --project src/ShopFlow.Drill -- run black-friday RATE=30");
        var measured = JsonSerializer.Deserialize<Measured>(File.ReadAllText(LoadTest.File))!;
        var policy = new Policy();

        Console.WriteLine($"Measured at {measured.PerSecond:0.0} visits per second with {measured.Replicas} x shop\n");
        Console.WriteLine("  Resource               per visit     100% busy at");
        foreach (var r in measured.Resources)
            Console.WriteLine($"  {r.Name,-22} {r.Demand * 1000,8:0.00} ms  {Laws.Ceiling(r.Demand, r.Units),6:0} visits/s{(r.Scales ? " for each replica" : ", however many replicas")}");
        var (first, at) = CapacityPlan.FirstToBreak(measured.Resources, measured.Replicas);
        Console.WriteLine($"\n  With {measured.Replicas} x shop, the first to break is the {first.Name}, at {at:0} visits/s.");

        Console.WriteLine($"\n  Plan: nothing more than {100 * policy.Target:0}% busy at the peak, and {policy.Spare} replica may be missing\n\n  Peak            Replicas");
        foreach (var peak in peaks.Length > 0 ? peaks : [10, 100, 200])
        {
            var plan = CapacityPlan.For(peak, measured.Resources, policy);
            Console.WriteLine($"  {peak,4:0} visits/s   {(plan.Possible ? $"{plan.Replicas}" : $"no number helps: the {plan.Limit!.Name} allows {plan.LimitAt:0} visits/s")}");
        }
    }
}
