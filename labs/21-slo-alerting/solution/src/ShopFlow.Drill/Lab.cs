using System.Diagnostics;
using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;

namespace ShopFlow.Drill;

/// <summary>The files, the containers and the Prometheus of this lab.</summary>
public static class Lab
{
    public const string Prometheus = "http://localhost:22190";
    public static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(3) };

    /// <summary>The folder with docker-compose.yml: start/ or solution/.</summary>
    public static string Folder { get; } = FindFolder();

    public static string File(string path) => Path.Combine(Folder, path);

    private static string FindFolder()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
            if (System.IO.File.Exists(Path.Combine(folder.FullName, "docker-compose.yml"))) return folder.FullName;
        throw new InvalidOperationException("There is no docker-compose.yml above this program");
    }

    public static async Task DockerAsync(params string[] arguments)
    {
        var start = new ProcessStartInfo("docker") { WorkingDirectory = Folder, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        var (output, errors) = (process.StandardOutput.ReadToEndAsync(), process.StandardError.ReadToEndAsync());
        await process.WaitForExitAsync();
        if (process.ExitCode != 0) throw new InvalidOperationException($"docker {string.Join(' ', arguments)}\n{await output}{await errors}\nIs \"docker compose up -d\" running?");
    }

    /// <summary>The first value of a PromQL query, or null when there is no such series.</summary>
    public static async Task<double?> ValueAsync(string query)
    {
        var result = await QueryAsync("query", new() { ["query"] = query });
        return result.GetArrayLength() == 0 ? null : double.Parse(result[0].GetProperty("value")[1].GetString()!, CultureInfo.InvariantCulture);
    }

    /// <summary>For every series the moments (Unix seconds) at which the query had a value.</summary>
    public static async Task<Dictionary<string, List<long>>> MomentsAsync(string query, DateTimeOffset from, DateTimeOffset to, int step)
    {
        const int most = 10_000;                                    // Prometheus refuses more than 11,000 points in one answer
        var parts = new List<(long From, long To)>();
        for (var start = from.ToUnixTimeSeconds(); start < to.ToUnixTimeSeconds(); start += most * step) parts.Add((start, Math.Min(start + (most - 1) * step, to.ToUnixTimeSeconds())));

        var moments = new Dictionary<string, List<long>>();
        foreach (var answer in await Task.WhenAll(parts.Select(p => QueryAsync("query_range", new() { ["query"] = query, ["start"] = $"{p.From}", ["end"] = $"{p.To}", ["step"] = $"{step}" }))))
            foreach (var series in answer.EnumerateArray())
            {
                var labels = series.GetProperty("metric").ToString();
                if (!moments.TryGetValue(labels, out var list)) moments[labels] = list = [];
                list.AddRange(series.GetProperty("values").EnumerateArray().Select(v => (long)v[0].GetDouble()));
            }
        return moments;
    }

    private static async Task<JsonElement> QueryAsync(string kind, Dictionary<string, string> form)
    {
        using var response = await Http.PostAsync($"{Prometheus}/api/v1/{kind}", new FormUrlEncodedContent(form));
        var answer = await response.Content.ReadFromJsonAsync<JsonElement>();
        return response.IsSuccessStatusCode ? answer.GetProperty("data").GetProperty("result") : throw new InvalidOperationException($"Prometheus says: {answer.GetProperty("error")}\n{form["query"]}");
    }
}
