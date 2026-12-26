using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace ShopFlow.Testing;

/// <summary>
/// Stands in for Catalog on a real port, so the HTTP client of Ordering, its timeouts and its retries are all part of the test.
/// The shape of the answer is not written here: it comes from the contract that Catalog checks in its own tests.
/// </summary>
public sealed class FakeCatalog : IAsyncDisposable
{
    private readonly WebApplication app;
    private readonly ConcurrentQueue<Func<HttpContext, Task>> troubles = new();
    private readonly ConcurrentDictionary<string, JsonNode> products = new();
    private int calls;

    private FakeCatalog(WebApplication app) => this.app = app;

    public string Url => app.Urls.Single();
    public int Calls => Volatile.Read(ref calls);

    public static async Task<FakeCatalog> StartAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        var app = builder.Build();
        var fake = new FakeCatalog(app);
        app.MapGet("/products/{sku}", fake.AnswerAsync);
        await app.StartAsync();
        return fake.Sells("TEA-01", 185_000);
    }

    /// <summary>Takes the answer from the contract and changes only values, never names.</summary>
    public FakeCatalog Sells(string sku, decimal unitPrice)
    {
        var product = Contract.Read("catalog-product.json");
        Contract.Set(product, "sku", sku);
        Contract.Set(product, "unitPrice", unitPrice);
        products[sku] = product;
        return this;
    }

    // Each trouble is for one call; the calls after that are fine again.
    public FakeCatalog Fails(int times = 1, int status = 500) => Next(times, http => { http.Response.StatusCode = status; return Task.CompletedTask; });
    public FakeCatalog HangsUp(int times = 1) => Next(times, http => { http.Abort(); return Task.CompletedTask; });
    public FakeCatalog NeverAnswers(int times = 1) => Next(times, http => Task.Delay(Timeout.Infinite, http.RequestAborted).ContinueWith(_ => { }, TaskScheduler.Default));

    /// <summary>For answers that break the contract on purpose.</summary>
    public FakeCatalog Says(string json, int times = 1) => Next(times, http => { http.Response.ContentType = "application/json"; return http.Response.WriteAsync(json); });

    /// <summary>The headers and half of the body, and then the line is dead.</summary>
    public FakeCatalog BreaksOffHalfway(int times = 1) => Next(times, async http =>
    {
        http.Response.ContentType = "application/json";
        http.Response.ContentLength = 100;
        await http.Response.WriteAsync("""{"sku":"TEA-01",""");
        await http.Response.Body.FlushAsync();
        http.Abort();
    });

    private FakeCatalog Next(int times, Func<HttpContext, Task> trouble)
    {
        for (var i = 0; i < times; i++) troubles.Enqueue(trouble);
        return this;
    }

    private async Task AnswerAsync(HttpContext http, string sku)
    {
        Interlocked.Increment(ref calls);
        if (troubles.TryDequeue(out var trouble)) await trouble(http);
        else if (products.TryGetValue(sku, out var product)) await http.Response.WriteAsJsonAsync(product);
        else http.Response.StatusCode = 404;
    }

    public ValueTask DisposeAsync() => app.DisposeAsync();
}
