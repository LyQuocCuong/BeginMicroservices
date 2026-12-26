using System.Runtime.CompilerServices;
using PactNet;
using PactNet.Infrastructure.Outputters;
using PactNet.Verifier;

namespace ShopFlow.Lab18.Tests;

/// <summary>Where the contracts are, and what every contract test has in common.</summary>
public static class Pacts
{
    /// <summary>solution/pacts, in Git: a change of a contract shows up in the pull request.</summary>
    public static readonly string Folder = Path.GetFullPath(Path.Combine(Here(), "..", "..", "pacts"));

    public static PactConfig Writing(string? folder = null) => new()
    {
        PactDir = folder ?? Folder,
        DefaultJsonSettings = System.Text.Json.JsonSerializerOptions.Web,
        Outputters = [new Output()]
    };

    public static PactVerifierConfig Reading(Output? output = null) => new() { Outputters = [output ?? new Output()], LogLevel = PactLogLevel.Warn };

    /// <summary>
    /// PactNet adds to an existing file and never takes away: a request that nobody makes any more would stay in the contract for ever.
    /// So the consumer tests start with no file.
    /// </summary>
    public static void StartAgain(string file)
    {
        Directory.CreateDirectory(Folder);
        File.Delete(Path.Combine(Folder, file));
    }

    // The native library sends anonymous usage statistics unless it is told not to. On Linux and macOS it does not see a variable
    // that is set here: set it for the whole build there. See README.
    [ModuleInitializer]
    internal static void NoStatistics() => Environment.SetEnvironmentVariable("PACT_DO_NOT_TRACK", "true");

    private static string Here([CallerFilePath] string file = "") => Path.GetDirectoryName(file)!;
}

/// <summary>PactNet writes to the console, which xUnit does not show. This sends it to the test, and keeps it for asserts.</summary>
public sealed class Output : IOutput
{
    private readonly System.Text.StringBuilder text = new();
    public override string ToString() => text.ToString();
    public void WriteLine(string line) { text.AppendLine(line); TestContext.Current.TestOutputHelper?.WriteLine(line); }
}
