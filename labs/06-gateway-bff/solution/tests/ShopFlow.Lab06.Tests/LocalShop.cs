using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using ShopFlow.Gateway;
using ShopFlow.Services;
using ShopFlow.Web.Bff;

namespace ShopFlow.Lab06.Tests;

/// <summary>The whole shop on free ports of this machine: real HTTP between real Kestrel servers, no mocks.</summary>
public sealed class LocalShop : IAsyncDisposable
{
    public const string Acme = "demo-key-acme", Globex = "demo-key-globex";

    private readonly List<WebApplication> _apps = [];
    private readonly HttpClient _http = new(new SocketsHttpHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(20) };

    public string Ordering { get; private set; } = "";
    public string Catalog { get; private set; } = "";
    public string Shipping { get; private set; } = "";
    public string Bff { get; private set; } = "";

    /// <summary>What the services behind the gateway see of a request: a stub that sends the headers back.</summary>
    public string Echo { get; private set; } = "";

    public static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static async Task<LocalShop> StartAsync(int sectionMs = 10_000)
    {
        var shop = new LocalShop();
        shop.Ordering = await shop.RunAsync(ServiceApp.Create(["--service", "ordering", "--Database:QueryMs", "0", .. AnyPort]));
        shop.Catalog = await shop.RunAsync(ServiceApp.Create(["--service", "catalog", .. AnyPort]));
        shop.Shipping = await shop.RunAsync(ServiceApp.Create(["--service", "shipping", .. AnyPort]));
        shop.Bff = await shop.RunAsync(BffApp.Create([
            "--Services:Ordering", shop.Ordering, "--Services:Catalog", shop.Catalog, "--Services:Shipping", shop.Shipping,
            "--Budget:OrderMs", "10000", "--Budget:SectionMs", $"{sectionMs}", .. AnyPort]));

        var echo = WebApplication.CreateSlimBuilder(AnyPort).Build();
        echo.Run(context => context.Response.WriteAsJsonAsync(context.Request.Headers.ToDictionary(h => h.Key, h => h.Value.ToString())));
        shop.Echo = await shop.RunAsync(echo);
        return shop;
    }

    /// <summary>Starts one gateway replica. Windows are a minute long, so no test depends on when a second begins.</summary>
    public async Task<string> AddGatewayAsync(LimitStore store = LimitStore.Off, string[]? settings = null, Action<WebApplication>? extra = null) =>
        await RunAsync(await GatewayApp.CreateAsync([
            "--ReverseProxy:Clusters:ordering:Destinations:one:Address", Ordering,
            "--ReverseProxy:Clusters:catalog:Destinations:one:Address", Catalog,
            "--ReverseProxy:Clusters:web-bff:Destinations:one:Address", Bff,
            "--RateLimiting:Store", $"{store}", "--RateLimiting:WindowMs", "60000", "--RateLimiting:RedisDeadlineMs", "5000",
            "--Clients:demo-key-acme:PermitLimit", "9", "--Clients:demo-key-globex:PermitLimit", "9",
            .. settings ?? [], .. AnyPort], extra));

    public async Task<string[]> AddGatewaysAsync(int count, LimitStore store, params string[] settings)
    {
        var gateways = new string[count];
        for (var i = 0; i < count; i++) gateways[i] = await AddGatewayAsync(store, settings);
        return gateways;
    }

    public async Task BreakAsync(string service, ChaosMode mode) =>
        (await _http.PostAsync($"{service}/chaos/{mode}", null, Ct)).EnsureSuccessStatusCode();

    public async Task<HttpResponseMessage> GetAsync(string url, string? apiKey = Acme, params (string Name, string Value)[] headers)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (apiKey is not null) request.Headers.Add("X-Api-Key", apiKey);
        foreach (var (name, value) in headers) request.Headers.Add(name, value);
        return await _http.SendAsync(request, Ct);
    }

    public async Task<JsonElement> GetJsonAsync(string url)
    {
        using var response = await GetAsync(url);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    /// <summary>Sends requests in parallel, taking turns between the gateways, and counts how many got through.</summary>
    public async Task<int> AcceptedAsync(string[] gateways, int requests, string? apiKey = Acme)
    {
        var statuses = await Task.WhenAll(Enumerable.Range(0, requests).Select(async i =>
        {
            using var response = await GetAsync($"{gateways[i % gateways.Length]}/api/orders/1", apiKey);
            return (int)response.StatusCode;
        }));
        statuses.ShouldAllBe(status => status == 200 || status == 429);
        return statuses.Count(status => status == 200);
    }

    public async ValueTask DisposeAsync()
    {
        _http.Dispose();
        foreach (var app in Enumerable.Reverse(_apps)) await app.DisposeAsync();
    }

    private static string[] AnyPort => ["--urls", "http://127.0.0.1:0", "--Logging:LogLevel:Default", "Error"];

    private async Task<string> RunAsync(WebApplication app)
    {
        _apps.Add(app);
        await app.StartAsync(Ct);
        return app.Urls.First();
    }
}
