using System.Net.Http.Json;
using System.Text.Json;

namespace ShopFlow.Cdc;

/// <param name="Connector">State of the connector object. It stays RUNNING while its task is dead, so never alert on this one alone.</param>
/// <param name="Task">State of the task, the part that really reads the WAL. NONE when it does not exist.</param>
/// <param name="Error">First line of the stack trace, when the task failed.</param>
public sealed record ConnectorStatus(string Connector, string Task, string? Error);

/// <summary>The few calls of the Kafka Connect REST API that this lab needs.</summary>
public sealed class ConnectClient(Uri address) : IDisposable
{
    private readonly HttpClient _http = new() { BaseAddress = address };

    /// <summary>Reads connectors/&lt;file&gt;.json. Keys that start with "_" are notes for people.</summary>
    public static Dictionary<string, string> Load(string file) =>
        JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "connectors", $"{file}.json")))!
            .Where(p => !p.Key.StartsWith('_')).ToDictionary();

    /// <summary>Creates the connector or changes its settings: PUT can be repeated, POST cannot.</summary>
    public async Task PutAsync(string name, IReadOnlyDictionary<string, string> config, CancellationToken ct = default) =>
        await SendAsync(() => _http.PutAsJsonAsync($"connectors/{name}/config", config, ct), ct);

    /// <summary>Ends the task but keeps the connector and its position. The replication slot stays in PostgreSQL!</summary>
    public async Task StopAsync(string name, CancellationToken ct = default)
    {
        await SendAsync(() => _http.PutAsync($"connectors/{name}/stop", null, ct), ct);
        await UntilAsync(name, s => s is { Connector: "STOPPED", Task: "NONE" }, ct);
    }

    public async Task ResumeAsync(string name, CancellationToken ct = default) =>
        await SendAsync(() => _http.PutAsync($"connectors/{name}/resume", null, ct), ct);

    /// <summary>Forgets where the connector was. Only allowed while it is stopped.</summary>
    public async Task ForgetPositionAsync(string name, CancellationToken ct = default) =>
        await SendAsync(() => _http.DeleteAsync($"connectors/{name}/offsets", ct), ct);

    public async Task DeleteAsync(string name, CancellationToken ct = default) =>
        await SendAsync(() => _http.DeleteAsync($"connectors/{name}", ct), ct);

    public async Task<ConnectorStatus?> StatusAsync(string name, CancellationToken ct = default)
    {
        using var response = await _http.GetAsync($"connectors/{name}/status", ct);
        if (!response.IsSuccessStatusCode) return null;
        var json = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        var task = json.GetProperty("tasks").EnumerateArray().FirstOrDefault();
        return new ConnectorStatus(
            json.GetProperty("connector").GetProperty("state").GetString()!,
            task.ValueKind == JsonValueKind.Undefined ? "NONE" : task.GetProperty("state").GetString()!,
            task.ValueKind != JsonValueKind.Undefined && task.TryGetProperty("trace", out var trace) ? Cause(trace.GetString()!) : null);
    }

    public Task<ConnectorStatus> UntilRunningAsync(string name, CancellationToken ct = default) => UntilAsync(name, s => s.Task == "RUNNING", ct);
    public Task<ConnectorStatus> UntilFailedAsync(string name, CancellationToken ct = default) => UntilAsync(name, s => s.Task == "FAILED", ct);

    public void Dispose() => _http.Dispose();

    private async Task<ConnectorStatus> UntilAsync(string name, Func<ConnectorStatus, bool> done, CancellationToken ct)
    {
        ConnectorStatus? last = null;
        for (var i = 0; i < 300; i++)
        {
            if (await StatusAsync(name, ct) is { } status && done(last = status)) return status;
            await Task.Delay(100, ct);
        }
        throw new TimeoutException($"Connector {name} is {last?.Connector}/{last?.Task} after 30 s. {last?.Error}");
    }

    private static async Task SendAsync(Func<Task<HttpResponseMessage>> call, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            using var response = await call();
            // 409: the worker is busy with a rebalance. It is over within seconds.
            if (response.StatusCode == System.Net.HttpStatusCode.Conflict && attempt < 60) { await Task.Delay(250, ct); continue; }
            if (response.IsSuccessStatusCode) return;
            throw new HttpRequestException($"Connect answered {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync(ct)}");
        }
    }

    private static string Cause(string trace) =>
        trace.Split('\n').LastOrDefault(l => l.StartsWith("Caused by: ", StringComparison.Ordinal))?["Caused by: ".Length..] ?? trace.Split('\n')[0];
}
