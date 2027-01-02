using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ShopFlow.Load;

/// <summary>The clients of the shop: they know addresses and documents, and nothing of our code.</summary>
public sealed class Shop(string operations) : IDisposable
{
    public const string Graph = "http://localhost:5340", Bff = "http://localhost:5344";
    private static readonly string[] Services = ["http://localhost:5341", "http://localhost:5342", "http://localhost:5343"];

    private readonly HttpClient _http = new(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(1) }) { Timeout = TimeSpan.FromSeconds(10) };

    public string Document(string path) => File.ReadAllText(Path.Combine(operations, path + ".graphql")).ReplaceLineEndings("\n");

    /// <summary>Like a real client: it sends the id of its document, not the text.</summary>
    public HttpRequestMessage Trusted(string path, object? variables = null, int customer = 1)
    {
        var id = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Document(path))));
        return Post($"{Graph}/graphql/persisted/{id}/{path.Split('/')[^1]}", new { variables = variables ?? new { } }, customer);
    }

    public HttpRequestMessage Text(string query, object? variables = null, int customer = 1, string? partnerKey = "demo-key-acme")
    {
        var request = Post($"{Graph}/graphql", new { query, variables = variables ?? new { } }, customer);
        if (partnerKey is not null) request.Headers.Add("X-Partner-Key", partnerKey);
        return request;
    }

    public static HttpRequestMessage Get(string url, int customer = 1)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Add("X-Customer-Id", customer.ToString());
        return request;
    }

    /// <summary>An answer counts when it is a 200 without "errors": GraphQL can say "200 OK" and mean no.</summary>
    public async Task<Answer> SendAsync(HttpRequestMessage request)
    {
        var start = TimeProvider.System.GetTimestamp();
        try
        {
            using var response = await _http.SendAsync(request);
            var body = await response.Content.ReadAsStringAsync();
            return new(response.IsSuccessStatusCode && !body.Contains("\"errors\":"), TimeProvider.System.GetElapsedTime(start), (int)response.StatusCode, body);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException)
        {
            return new(false, TimeProvider.System.GetElapsedTime(start), 0, e.Message);
        }
        finally { request.Dispose(); }
    }

    /// <summary>How many SQL statements Catalog, Ordering and Inventory have run since they started. Null: the service does not answer.</summary>
    public async Task<long?[]> StatementsAsync() => await Task.WhenAll(Services.Select(async url =>
    {
        try { return (long?)JsonDocument.Parse(await _http.GetStringAsync(url + "/stats")).RootElement.GetProperty("statements").GetInt64(); }
        catch (HttpRequestException) { return null; }
    }));

    public void Dispose() => _http.Dispose();

    private static HttpRequestMessage Post(string url, object body, int customer)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json") };
        request.Headers.Add("X-Customer-Id", customer.ToString());
        request.Headers.Accept.ParseAdd("application/graphql-response+json");
        return request;
    }
}

public sealed record Answer(bool Ok, TimeSpan Time, int Status, string Body);
