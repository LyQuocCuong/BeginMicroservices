using System.Diagnostics;
using System.Xml.Linq;
using ShopFlow.FlakyHunter;

// dotnet run --project src/ShopFlow.FlakyHunter -- <test program> [runs] [more arguments for the test program]
// Runs the same tests again and again without changing anything, and says which of them cannot make up their mind.
if (args.Length == 0 || !File.Exists(args[0])) { Console.Error.WriteLine("Usage: FlakyHunter <path of a *.Tests.exe> [runs] [arguments]"); return 2; }
var times = args.Length > 1 ? int.Parse(args[1]) : 10;
var folder = Directory.CreateTempSubdirectory("flaky-");
List<XDocument> runs = [];
List<TimeSpan> took = [];
for (var run = 1; run <= times; run++)
{
    var result = Path.Combine(folder.FullName, $"{run}.xml");
    var watch = Stopwatch.StartNew();
    using var tests = Process.Start(new ProcessStartInfo(Path.GetFullPath(args[0]), [.. args.Skip(2), "-xml", result]) { RedirectStandardOutput = true })!;
    await tests.StandardOutput.ReadToEndAsync();
    await tests.WaitForExitAsync();
    if (!File.Exists(result)) { Console.Error.WriteLine("The test program ended without a result."); return 2; }
    took.Add(watch.Elapsed);
    runs.Add(XDocument.Load(result));
    var red = runs[^1].Descendants("test").Count(t => (string?)t.Attribute("result") == "Fail");
    Console.WriteLine($"run {run,3}: {(red == 0 ? "green" : $"{red} red"),-8} {watch.Elapsed.TotalSeconds,6:0.0} s");
}
folder.Delete(recursive: true);

var report = Report.Read(runs);
Console.WriteLine();
foreach (var test in report.Where(t => t.Verdict != Verdict.Stable))
    Console.WriteLine($"{test.Verdict,-6} {test.Failed,3} of {test.Failed + test.Passed} red   {test.Name}");
var greenRuns = runs.Count(run => run.Descendants("test").All(t => (string?)t.Attribute("result") != "Fail"));
Console.WriteLine($"{report.Count} tests, {report.Count(t => t.Verdict == Verdict.Flaky)} flaky, {report.Count(t => t.Verdict == Verdict.Broken)} broken. {greenRuns} of {times} runs were green. A run takes {took.Average(t => t.TotalSeconds):0.0} s.");
if (report.All(t => t.Verdict == Verdict.Stable))
    Console.WriteLine($"Nothing found. {times} runs would show (95 %) a test that fails at least {(1 - Math.Pow(0.05, 1.0 / times)) * 100:0} % of the time, not a rarer one.");
return report.All(t => t.Verdict == Verdict.Stable) ? 0 : 1;
