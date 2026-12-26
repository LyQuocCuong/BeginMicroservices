using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Hosting;
using ShopFlow.ServiceDefaults;

namespace ShopFlow.Platform.Tests;

/// <summary>A real port, because the point is what happens to connections when the process is told to stop.</summary>
public sealed class GracefulShutdownTests
{
    [Fact]
    public async Task On_shutdown_a_running_request_is_finished_and_no_new_one_is_taken()
    {
        var ct = TestContext.Current.CancellationToken;
        var arrived = new TaskCompletionSource();
        var finish = new TaskCompletionSource();
        var builder = WebApplication.CreateBuilder();
        builder.AddServiceDefaults();
        await using var app = builder.Build();
        app.UseServiceDefaults();
        app.MapGet("/slow", async () => { arrived.SetResult(); await finish.Task; return "done"; });
        app.Urls.Add("http://127.0.0.1:0");
        await app.StartAsync(ct);
        using var running = new HttpClient { BaseAddress = new(app.Urls.Single()) };
        using var late = new HttpClient { BaseAddress = running.BaseAddress };

        var answer = running.GetStringAsync("/slow", ct);
        await arrived.Task.WaitAsync(ct);
        var stopping = app.StopAsync(ct);
        await UntilRefusedAsync(late, ct);

        stopping.IsCompleted.ShouldBeFalse("the process must wait for the running request");
        finish.SetResult();
        (await answer).ShouldBe("done");
        await stopping;
    }

    private static async Task UntilRefusedAsync(HttpClient http, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(10));
        while (true)
        {
            try { await http.GetAsync("/health/live", deadline.Token); }
            catch (HttpRequestException) { return; }
        }
    }
}
