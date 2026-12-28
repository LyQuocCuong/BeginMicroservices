using System.Diagnostics;

namespace ShopFlow.Pipeline;

public sealed record Source(string Repository, string Ref, string Commit);

public static class Git
{
    public static Source Head(string repository) => new(
        Run(repository, "config", "--get", "remote.origin.url")!.Trim(), Run(repository, "symbolic-ref", "HEAD")!.Trim(), Run(repository, "rev-parse", "HEAD")!.Trim());

    /// <summary>Null when git does not know the commit, for example in a shallow clone.</summary>
    public static string[]? ChangedFiles(string repository, string since) =>
        Run(repository, "diff", "--name-only", "--no-renames", since, "HEAD")?.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static string? Run(string repository, params string[] arguments)
    {
        var start = new ProcessStartInfo("git", ["-C", repository, .. arguments]) { RedirectStandardOutput = true, RedirectStandardError = true };
        using var git = Process.Start(start)!;
        var error = git.StandardError.ReadToEndAsync();
        var output = git.StandardOutput.ReadToEnd();
        git.WaitForExit();
        _ = error.Result;
        return git.ExitCode == 0 ? output : null;
    }
}
