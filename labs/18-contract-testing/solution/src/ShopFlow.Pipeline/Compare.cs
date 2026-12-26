using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Net.Http.Json;
using System.Text.Json;

namespace ShopFlow.Pipeline;

/// <summary>Makes the same changes in Catalog and looks who notices: the own tests, a diff of the OpenAPI document, Pact, the real services together.</summary>
public sealed class Compare(string root, Compare.Run run, Compare.Test test)
{
    public delegate Task<CliResult> Run(string program, IReadOnlyList<string> arguments, Dictionary<string, string?>? settings = null);
    public delegate Task<CliResult> Test(string[] testClasses, Dictionary<string, string?>? settings = null);

    private static readonly (string Change, string Text)[] Changes =
    [
        ("drop-unitsPerBox", "unitsPerBox is gone"), ("rename", "ForSale is now called Active"), ("thousands", "price in thousands"),
        ("text-price", "price as text"), ("drop-barcode", "barcode is gone")
    ];

    private readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(5) };
    private readonly string folder = Directory.CreateTempSubdirectory("sf18-compare-").FullName;

    public async Task<int> RunAsync()
    {
        await TogetherAsync(null, "before.json");
        Console.WriteLine($"{"change in Catalog",-30} {"own tests",-16} {"OpenAPI diff",-18} {"Pact",-16} real services together");
        foreach (var (change, text) in Changes)
        {
            Dictionary<string, string?> settings = new() { ["Catalog__Change"] = change, ["PACT_DO_NOT_TRACK"] = "true" };
            var own = await TimedAsync(async () =>
                (await test(["ShopFlow.Lab18.Tests.Catalog.CatalogOwnTests", "ShopFlow.Lab18.Tests.Ordering.OrderingOwnTests"], settings)).ExitCode == 0 ? "green" : "RED");
            var pact = await TimedAsync(async () => (await test(["ShopFlow.Lab18.Tests.Catalog.CatalogVerification"], settings)).ExitCode == 0 ? "green" : "RED");
            var together = await TimedAsync(() => TogetherAsync(change, "after.json"));
            var diff = await TimedAsync(async () => (await run("docker", ["run", "--rm", "--network", "none", "-v", $"{folder}:/work:ro", "-w", "/work",
                "tufin/oasdiff:v1.46.0", "breaking", "--fail-on", "WARN", "before.json", "after.json"])).ExitCode == 0 ? "green" : "RED");
            Console.WriteLine($"{text,-30} {own,-16} {diff,-18} {pact,-16} {together}");
        }
        return 0;
    }

    /// <summary>Starts both services, orders 30 bags of tea, and saves the OpenAPI document.</summary>
    private async Task<string> TogetherAsync(string? change, string document)
    {
        using var catalog = await StartAsync("Catalog", 5280, $"--Catalog:Change={change}");
        using var ordering = await StartAsync("Ordering", 5281);
        try
        {
            await File.WriteAllTextAsync(Path.Combine(folder, document), await http.GetStringAsync("http://localhost:5280/openapi/v1.json"));
            using var answer = await http.PostAsJsonAsync("http://localhost:5281/orders", new { customerId = "lan", sku = "TEA-01", quantity = 30 });
            if (!answer.IsSuccessStatusCode) return $"RED: {(int)answer.StatusCode}";
            var total = (await answer.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("total").GetDecimal();
            return total == 5_595_000 ? "green" : FormattableString.Invariant($"RED: 201, but total {total:N0}");
        }
        finally { catalog.Kill(); ordering.Kill(); await Task.WhenAll(catalog.WaitForExitAsync(), ordering.WaitForExitAsync()); }
    }

    private async Task<Process> StartAsync(string service, int port, params string[] settings)
    {
        var build = Path.GetFileName(Path.GetDirectoryName(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar))!);   // Debug or Release, like this program
        var program = Path.Combine(root, "src", $"ShopFlow.{service}", "bin", build, "net10.0", $"ShopFlow.{service}.dll");
        if (IsOpen(port)) throw new InvalidOperationException($"Port {port} is in use. Stop {service} first.");
        var process = Process.Start(new ProcessStartInfo("dotnet", [program, "--urls", $"http://localhost:{port}", "--Logging:LogLevel:Default=None", .. settings])
            { WorkingDirectory = Path.GetDirectoryName(program) })!;
        for (var i = 0; i < 200 && !process.HasExited; i++, await Task.Delay(25))
            if (IsOpen(port)) return process;
        process.Kill();
        throw new InvalidOperationException($"{service} does not start.");
    }

    // Looks at the list of open ports. Calling a closed port costs about two seconds on Windows, and that would be in the measurement.
    private static bool IsOpen(int port) => IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(e => e.Port == port);

    private static async Task<string> TimedAsync(Func<Task<string>> work)
    {
        var clock = Stopwatch.StartNew();
        var result = await work();
        return FormattableString.Invariant($"{result} ({clock.Elapsed.TotalSeconds:F1} s)");
    }
}
