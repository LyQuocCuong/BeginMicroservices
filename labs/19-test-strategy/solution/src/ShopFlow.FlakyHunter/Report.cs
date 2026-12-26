using System.Globalization;
using System.Xml.Linq;

namespace ShopFlow.FlakyHunter;

public enum Verdict { Stable, Flaky, Broken }

public sealed record TestRuns(string Name, int Passed, int Failed, TimeSpan Slowest)
{
    /// <summary>Always red is a bug. Sometimes red, with the same code: that is flaky.</summary>
    public Verdict Verdict => Failed == 0 ? Verdict.Stable : Passed == 0 ? Verdict.Broken : Verdict.Flaky;
    public double FailureRate => (double)Failed / (Passed + Failed);
}

public static class Report
{
    /// <summary>Reads the results of many runs of the same tests (xUnit v2+ XML), worst first. Skipped tests say nothing.</summary>
    public static IReadOnlyList<TestRuns> Read(IEnumerable<XDocument> runs) =>
        [.. runs.SelectMany(run => run.Descendants("test"))
            .Where(test => (string?)test.Attribute("result") is "Pass" or "Fail")
            .GroupBy(test => (string)test.Attribute("name")!)
            .Select(test => new TestRuns(test.Key, test.Count(t => (string?)t.Attribute("result") == "Pass"), test.Count(t => (string?)t.Attribute("result") == "Fail"),
                TimeSpan.FromSeconds(test.Max(t => double.Parse((string)t.Attribute("time")!, CultureInfo.InvariantCulture)))))
            .OrderByDescending(test => test.FailureRate).ThenBy(test => test.Name, StringComparer.Ordinal)];

    /// <summary>The chance that the whole suite is green although the code is fine: every flaky test has to be lucky at the same time.</summary>
    public static double ChanceOfGreen(IEnumerable<TestRuns> tests) => tests.Where(t => t.Verdict == Verdict.Flaky).Aggregate(1.0, (chance, t) => chance * (1 - t.FailureRate));

    /// <summary>
    /// After this many green runs in a row, a test that fails with this rate would have been caught with 95 % certainty.
    /// 3 green runs prove nothing about a test that fails once in 20 times.
    /// </summary>
    public static int RunsNeeded(double failureRate) => (int)Math.Ceiling(Math.Log(0.05) / Math.Log(1 - failureRate));
}
