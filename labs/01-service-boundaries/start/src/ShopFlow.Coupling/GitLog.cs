using System.Diagnostics;

namespace ShopFlow.Coupling;

/// <summary>One commit: what the team wanted, and the files they had to touch for it.</summary>
public sealed record Change(string Id, string Subject, IReadOnlyList<string> Files);

public static class GitLog
{
    /// <summary>A header line per commit ("--hash|subject"), then one line per file, then a blank line.</summary>
    public static readonly string[] Arguments = ["log", "--no-merges", "--name-only", "--pretty=format:--%h|%s"];

    public static IReadOnlyList<Change> Parse(IEnumerable<string> lines)
    {
        var changes = new List<Change>();
        List<string>? files = null;
        foreach (var line in lines.Select(l => l.Trim()).Where(l => l.Length > 0))
        {
            if (line.StartsWith("--"))
            {
                var separator = line.IndexOf('|');
                files = [];
                changes.Add(new Change(line[2..separator], line[(separator + 1)..], files));
            }
            else files?.Add(line);
        }
        return changes;
    }

    /// <summary>Reads the history of a repository on this machine. Read-only: it only runs "git log".</summary>
    public static IReadOnlyList<Change> ReadRepository(string path)
    {
        var start = new ProcessStartInfo("git") { RedirectStandardOutput = true, StandardOutputEncoding = System.Text.Encoding.UTF8 };
        foreach (var argument in new[] { "-C", path, "-c", "core.quotepath=off" }.Concat(Arguments)) start.ArgumentList.Add(argument);
        using var git = Process.Start(start)!;
        var output = git.StandardOutput.ReadToEnd();
        git.WaitForExit();
        if (git.ExitCode != 0) throw new InvalidOperationException($"git log failed in '{path}' (exit code {git.ExitCode})");
        return Parse(output.Split('\n'));
    }
}
