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
        // TODO Lab 19 (3): somebody typed this answer last year. Take it from contracts/catalog-product.json, which Catalog checks in its
        //   own tests, and change only the values (Contract.Read, Contract.Set). Then see which tests of Ordering go red, and why.
        var product = new JsonObject { ["sku"] = sku, ["price"] = unitPrice };
        products[sku] = product;
        return this;
    }

    // Each trouble is for one call; the calls after that are fine again.
    // TODO Lab 19 (4): use Next(times, http => ...). http.Abort() cuts the line. Silence must end when the caller hangs up (http.RequestAborted),
    //   or the fake can never be stopped. For half an answer: promise a ContentLength, write less, flush, and cut the line.
    public FakeCatalog Fails(int times = 1, int status = 500) => throw new NotImplementedException("TODO Lab 19 (4)");
    public FakeCatalog HangsUp(int times = 1) => throw new NotImplementedException("TODO Lab 19 (4)");
    public FakeCatalog NeverAnswers(int times = 1) => throw new NotImplementedException("TODO Lab 19 (4)");
    public FakeCatalog BreaksOffHalfway(int times = 1) => throw new NotImplementedException("TODO Lab 19 (4)");

    /// <summary>For answers that break the contract on purpose.</summary>
    public FakeCatalog Says(string json, int times = 1) => Next(times, http => { http.Response.ContentType = "application/json"; return http.Response.WriteAsync(json); });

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
