using System.Diagnostics;
using System.Formats.Tar;
using System.Net;
using System.Text;

namespace ShopFlow.Lab24.Tests;

public sealed record Finished(int ExitCode, string Output);

/// <summary>The docker command line: the tests use the same tool as the pipeline (Testcontainers cannot pass build secrets).</summary>
public static class Docker
{
    public static string LabFolder { get; } = FindLabFolder();

    public static async Task<Finished> Run(string file, string folder, IReadOnlyDictionary<string, string>? environment, params string[] args)
    {
        var start = new ProcessStartInfo(file, args)
        {
            WorkingDirectory = folder, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var (name, value) in environment ?? new Dictionary<string, string>()) start.Environment[name] = value;
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromMinutes(5));
        return new(process.ExitCode, await output + await error);
    }

    public static Task<Finished> Try(params string[] args) => Run("docker", LabFolder, null, args);

    public static async Task<string> Do(params string[] args)
    {
        var done = await Try(args);
        return done.ExitCode == 0 ? done.Output.Trim() : throw new InvalidOperationException($"docker {string.Join(' ', args)}\n{done.Output}");
    }

    /// <summary>The token is offered in both ways, so the old Dockerfile (ARG) builds as well as the new one (secret).</summary>
    public static async Task<string> Build(string dockerfile, string tag, string token, string? folder = null)
    {
        var built = await Run("docker", folder ?? LabFolder, new Dictionary<string, string> { ["FEED_TOKEN"] = token },
            "build", "--progress", "plain", "--build-arg", "FEED_TOKEN", "--secret", "id=feed_token,env=FEED_TOKEN", "-f", dockerfile, "-t", tag, ".");
        return built.ExitCode == 0 ? built.Output : throw new InvalidOperationException(built.Output);
    }

    /// <summary>Every file of the image: its path, and its bytes when it is small enough to hold a secret by accident.</summary>
    public static async Task ReadFiles(string image, Action<string, byte[]?> file)
    {
        var id = await Do("create", image);
        try
        {
            using var export = Process.Start(new ProcessStartInfo("docker", ["export", id]) { RedirectStandardOutput = true })!;
            await using var tar = new TarReader(export.StandardOutput.BaseStream);
            while (await tar.GetNextEntryAsync() is { } entry)
            {
                if (entry.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile)) continue;
                byte[]? bytes = null;
                if (entry is { DataStream: { } data, Length: < 1_000_000 }) { bytes = new byte[entry.Length]; await data.ReadExactlyAsync(bytes); }
                file("/" + entry.Name.TrimStart('.', '/'), bytes);
            }
        }
        finally { await Do("rm", "-f", id); }
    }

    /// <summary>A copy of the lab without build output, to change files in.</summary>
    public static string CopyOfLab()
    {
        var copy = Directory.CreateTempSubdirectory("sf24-").FullName;
        foreach (var file in Directory.EnumerateFiles(LabFolder, "*", SearchOption.AllDirectories))
        {
            var name = Path.GetRelativePath(LabFolder, file);
            if (name.Split(Path.DirectorySeparatorChar).Any(p => p is "bin" or "obj" or "out" or "tests" or "TestResults")) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(copy, name))!);
            File.Copy(file, Path.Combine(copy, name));
        }
        return copy;
    }

    private static string FindLabFolder()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder.FullName, "ShopFlow.Lab24.slnx"))) folder = folder.Parent!;
        return folder.FullName;
    }
}

/// <summary>A container as strict as the cluster will be: no root file system to write to, no capabilities, little memory.</summary>
public sealed class Running : IAsyncDisposable
{
    public required string Id { get; init; }
    public required HttpClient Http { get; init; }

    public static async Task<Running> Start(string image, params string[] options)
    {
        var id = await Docker.Do(["run", "-d", "--read-only", "--cap-drop", "ALL", "--security-opt", "no-new-privileges",
            "--memory", "256m", "--cpus", "1", "-p", "127.0.0.1::8080", .. options, image]);
        try
        {
            var address = (await Docker.Do("port", id, "8080/tcp")).Split('\n')[0].Trim();
            var http = new HttpClient { BaseAddress = new($"http://{address}"), Timeout = TimeSpan.FromSeconds(5) };
            var deadline = DateTime.UtcNow.AddSeconds(30);
            while (true)
            {
                try { if ((await http.GetAsync("/health")).StatusCode == HttpStatusCode.OK) return new() { Id = id, Http = http }; }
                catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { }
                if (DateTime.UtcNow > deadline) throw new TimeoutException($"{image} is not healthy.\n{(await Docker.Try("logs", id)).Output}");
                await Task.Delay(100);
            }
        }
        catch { await Docker.Try("rm", "-f", id); throw; }
    }

    public async ValueTask DisposeAsync()
    {
        Http.Dispose();
        await Docker.Try("rm", "-f", Id);
    }
}
