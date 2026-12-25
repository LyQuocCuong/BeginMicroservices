using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ShopFlow.Ordering;
using ShopFlow.Payment;
using ShopFlow.Web;

namespace ShopFlow.Lab07.Tests;

/// <summary>Starts the real services on free ports, with exactly the settings of the test and a bank the test controls.</summary>
public abstract class ShopTest(PostgresFixture postgres) : IAsyncLifetime
{
    private readonly List<WebApplication> _apps = [];
    private readonly HttpClient _http = new();

    protected static CancellationToken Ct => TestContext.Current.CancellationToken;
    protected FakeBank Bank { get; } = new();

    protected async Task<string> StartPaymentAsync(params (string, string)[] settings)
    {
        var database = await postgres.NewDatabaseAsync("payment");
        return await StartAsync(await PaymentApp.CreateAsync([], builder =>
        {
            Use(builder, [("ConnectionStrings:payment", database), .. settings]);
            builder.Services.AddSingleton<ICardProvider>(Bank);
        }));
    }

    protected async Task<WebApplication> StartOrderingAsync(string payment, int poolSize = 10, int waitSeconds = 15, params (string, string)[] settings)
    {
        var database = await postgres.NewDatabaseAsync("ordering", poolSize, waitSeconds);
        var app = await OrderingApp.CreateAsync([], builder => Use(builder,
            [("ConnectionStrings:ordering", database), ("Services:Payment", payment), .. settings]));
        await StartAsync(app);
        return app;
    }

    protected Task<string> StartWebAsync(string ordering, params (string, string)[] settings) =>
        StartAsync(WebApp.Create([], builder => Use(builder, [("Services:Ordering", ordering), .. settings])));

    protected async Task<string> StartAsync(WebApplication app)
    {
        _apps.Add(app);
        await app.StartAsync(Ct);
        return app.Urls.Single();
    }

    protected Task<HttpResponseMessage> GetAsync(string url) => _http.GetAsync(url, Ct);

    protected Task<HttpResponseMessage> PayAsync(string payment, Guid order, decimal amount = 100, long? budgetMs = null, CancellationToken? ct = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, $"{payment}/payments/{order}") { Content = JsonContent.Create(new { amount }) };
        if (budgetMs is { } ms) request.Headers.Add("X-Budget-Ms", ms.ToString());
        return _http.SendAsync(request, ct ?? Ct);
    }

    protected Task<HttpResponseMessage> OrderAsync(string ordering, Guid id, decimal total = 100) =>
        _http.PutAsJsonAsync($"{ordering}/orders/{id}", new { sku = "PHONE", total }, Ct);

    protected Task<HttpResponseMessage> CheckoutAsync(string web, Guid? id = null) =>
        _http.PostAsJsonAsync($"{web}/checkout", new { orderId = id ?? Guid.NewGuid(), sku = "PHONE", total = 100 }, Ct);

    private static void Use(WebApplicationBuilder builder, IEnumerable<(string Key, string Value)> settings)
    {
        builder.Configuration.Sources.Clear();   // no appsettings.json, no environment: the test says it all
        builder.Configuration.AddInMemoryCollection(settings.Select(s => KeyValuePair.Create(s.Key, (string?)s.Value)));
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
    }

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync()
    {
        Bank.Release();
        foreach (var app in Enumerable.Reverse(_apps)) await app.DisposeAsync();
        _http.Dispose();
    }
}
