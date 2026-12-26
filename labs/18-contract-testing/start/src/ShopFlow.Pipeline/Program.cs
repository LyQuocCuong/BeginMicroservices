using System.Diagnostics;
using ShopFlow.Pipeline;

// What the CI server of each team does, one command per step:
//   publish <ordering|notification> <version>              run the consumer tests, hand in the contracts
//   verify  <catalog|ordering> <version> [change]          check this version of a provider against the contracts in the broker
//   deploy  <catalog|ordering|notification> <version>      may it go to production? if yes: deploy and tell the broker
//   matrix  <consumer> <provider>                          which versions were checked against each other
//   compare                                                five changes of Catalog, four ways to find out
// Options: --branch <name> (default main).
var root = FindRoot();
var build = AppContext.BaseDirectory.Contains("Release") ? "Release" : "Debug";
var branch = Option("--branch") ?? "main";
var words = args.Where((a, i) => a != "--branch" && (i == 0 || args[i - 1] != "--branch")).ToArray();
const string Tests = "ShopFlow.Lab18.Tests";
Dictionary<string, string> names = new() { ["catalog"] = "Catalog", ["ordering"] = "Ordering", ["notification"] = "Notification" };
Dictionary<string, (string Class, string File)> consumers = new()
{
    ["ordering"] = ($"{Tests}.Ordering.CatalogContract", "Ordering-Catalog.json"),
    ["notification"] = ($"{Tests}.Notification.OrderingContract", "Notification-Ordering.json")
};
Dictionary<string, (string Class, string Setting)> providers = new()
{
    ["catalog"] = ($"{Tests}.Catalog.CatalogVerification", "Catalog__Change"),
    ["ordering"] = ($"{Tests}.Ordering.OrderingVerification", "Ordering__Change")
};

PactCli pact = arguments => RunAsync("docker", ["compose", "-f", Path.Combine(root, "..", "docker-compose.yml"), "exec", "-T", "cli", "pact", "broker", .. arguments]);
var gate = new Gate(pact);

switch (words)
{
    case ["publish", var service, var version] when consumers.TryGetValue(service, out var consumer):
        if (await TestAsync([consumer.Class]) is { ExitCode: not 0 } red) return Fail(red.Output);
        await RunAsync("docker", ["cp", Path.Combine(root, "pacts", consumer.File), $"sf18-cli:/tmp/{consumer.File}"]);
        try { await gate.PublishAsync(version, branch, $"/tmp/{consumer.File}"); }
        catch (InvalidOperationException refused) { return Fail(refused.Message.Trim()); }
        return Good($"{names[service]} {version} ({branch}) handed in its contract. See http://localhost:21800");

    case ["verify", var service, var version, .. var rest] when providers.TryGetValue(service, out var provider):
        var verified = await TestAsync([provider.Class], new()
        {
            ["PACT_BROKER"] = "http://localhost:21800", ["PACT_VERSION"] = version, ["PACT_BRANCH"] = branch, ["PACT_DO_NOT_TRACK"] = "true",
            [provider.Setting] = rest.FirstOrDefault()
        });
        Console.WriteLine(Verdict(verified.Output));
        return verified.ExitCode == 0 ? Good($"{names[service]} {version}: this build may go on. The broker knows the results.") : Fail($"{names[service]} {version}: this build stops here. The broker knows the results.");

    case ["deploy", var service, var version] when names.TryGetValue(service, out var name):
        var clock = Stopwatch.StartNew();
        var (deployed, answer) = await gate.DeployAsync(name, version, () => Task.CompletedTask);   // the lab has no real servers
        Console.WriteLine(answer.Trim());
        return deployed ? Good($"{name} {version} runs in production ({clock.Elapsed.TotalSeconds:F1} s).") : Fail($"BLOCKED: {name} {version} does not go to production ({clock.Elapsed.TotalSeconds:F1} s).");

    case ["matrix", var consumer, var provider]:
        Console.WriteLine((await pact("can-i-deploy", "--pacticipant", names[consumer], "--pacticipant", names[provider], "--dry-run")).Output);
        return 0;

    case ["compare"]: return await new Compare(root, RunAsync, TestAsync).RunAsync();
    default:
        Console.WriteLine("publish <ordering|notification> <version> | verify <catalog|ordering> <version> [change] | deploy <service> <version> | matrix <consumer> <provider> | compare   [--branch name]");
        return 2;
}

// --no-build: the pipeline checks what "dotnet build" made, like the CI server checks what it is going to ship.
Task<CliResult> TestAsync(string[] testClasses, Dictionary<string, string?>? settings = null) =>
    RunAsync("dotnet", ["test", "--project", Path.Combine(root, "tests", Tests), "-c", build, "--no-build", "--filter-class", .. testClasses, "--output", "Detailed"], settings);

static async Task<CliResult> RunAsync(string program, IReadOnlyList<string> arguments, Dictionary<string, string?>? settings = null)
{
    var start = new ProcessStartInfo(program, arguments) { RedirectStandardOutput = true, RedirectStandardError = true };
    foreach (var (key, value) in settings ?? []) start.Environment[key] = value;
    using var process = Process.Start(start)!;
    var (output, error) = (process.StandardOutput.ReadToEndAsync(), process.StandardError.ReadToEndAsync());
    await process.WaitForExitAsync();
    return new(process.ExitCode, await output + await error);
}

// The part of the verifier's report that a person wants to read.
static string Verdict(string output)
{
    var lines = output.Split('\n').Select(l => l.TrimEnd()).SkipWhile(l => !l.Contains("Verifying a pact between")).TakeWhile(l => !l.Contains("Verifier Logs") && !l.Contains("Error output") && !l.Contains("Test run summary"));
    var text = string.Join('\n', lines).TrimEnd();
    return text.Length == 0 ? output.Trim() : text;
}

string? Option(string name) => Array.IndexOf(args, name) is >= 0 and var i && i + 1 < args.Length ? args[i + 1] : null;
static int Good(string text) { Console.WriteLine(text); return 0; }
static int Fail(string text) { Console.WriteLine(text); return 1; }
static string FindRoot()
{
    for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        if (File.Exists(Path.Combine(folder.FullName, "ShopFlow.Lab18.slnx"))) return folder.FullName;
    throw new InvalidOperationException("Run this from the folder of the lab.");
}
