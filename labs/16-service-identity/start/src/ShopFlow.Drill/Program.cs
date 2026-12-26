using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;
using ShopFlow.Identity;

// Asks the running services (Ordering 5261, Payment 5262) and Keycloak (21600). Every token in here is for the lab only.
const string Authority = "http://localhost:21600/realms/shopflow";
const string RefundOnce = "http://localhost:5262/payments/SF-1001/refund";
using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };

switch (args)
{
    case ["who"]: await WhoAsync(); break;
    case ["steal"]: await StealAsync(); break;
    case ["refund", var user]: await RefundAsync(user); break;
    case ["price"]: await PriceAsync(); break;
    case ["rotate"]: await RotateAsync(); break;
    case ["watch"]: await WatchAsync(); break;
    default: Console.WriteLine("who | steal | refund <lan|nam> | price | rotate | watch"); return 1;
}
return 0;

// The same user, three tokens.
async Task WhoAsync()
{
    var tokens = OrderingTokens(new TokenCache());
    var nam = await SignInAsync("nam");
    Show("Nam signs in at the web site", nam);
    Show("Ordering exchanges it to call Payment", await tokens.OnBehalfOfAsync(nam, "payment", "payments.refund", default));
    Show("Ordering on its own account", await tokens.AsMyselfAsync("payments.read", default));
}

// Somebody has taken over the container of Notification and uses what he finds there.
async Task StealAsync()
{
    var stolen = await AskAsync(("grant_type", "client_credentials"), ("client_id", "notification"), ("client_secret", "notification-dev-secret"), ("scope", "orders.contact"));
    Console.WriteLine($"no token              -> refund at Payment: {await SendAsync(HttpMethod.Post, RefundOnce, null)}");
    Console.WriteLine($"token of Notification -> refund at Payment: {await SendAsync(HttpMethod.Post, RefundOnce, stolen)}");
    Console.WriteLine($"token of Notification -> contact at Ordering: {await SendAsync(HttpMethod.Get, "http://localhost:5261/orders/SF-1001/contact", stolen)}");
}

async Task RefundAsync(string user) =>
    Console.WriteLine($"{user} -> Ordering -> Payment: {await SendAsync(HttpMethod.Post, "http://localhost:5261/orders/SF-1002/refund", await SignInAsync(user))}");

// What does the exchange cost? The call to Payment is in all numbers.
async Task PriceAsync()
{
    const int calls = 400, parallel = 20;
    var users = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => SignInAsync("nam")));
    var cached = OrderingTokens(new TokenCache());
    foreach (var user in users) await cached.OnBehalfOfAsync(user, "payment", "payments.refund", default);
    var ready = await cached.OnBehalfOfAsync(users[0], "payment", "payments.refund", default);

    await MeasureAsync("warm up", _ => Task.FromResult(ready), print: false);
    await MeasureAsync("token already there", _ => Task.FromResult(ready));
    await MeasureAsync("exchange, cached", i => cached.OnBehalfOfAsync(users[i % users.Length], "payment", "payments.refund", default));
    await MeasureAsync("exchange every time", i => OrderingTokens(new TokenCache()).OnBehalfOfAsync(users[i % users.Length], "payment", "payments.refund", default));

    async Task MeasureAsync(string name, Func<int, Task<string>> token, bool print = true)
    {
        var (times, total) = (new double[calls], Stopwatch.StartNew());
        await Parallel.ForAsync(0, calls, new ParallelOptions { MaxDegreeOfParallelism = parallel }, async (i, _) =>
        {
            var watch = Stopwatch.StartNew();
            var status = await SendAsync(HttpMethod.Post, RefundOnce, await token(i));
            if (status != 200) throw new InvalidOperationException($"Payment said {status}");
            times[i] = watch.Elapsed.TotalMilliseconds;
        });
        var seconds = total.Elapsed.TotalSeconds;
        Array.Sort(times);
        if (print) Console.WriteLine($"{name,-22} p50 {times[calls / 2],6:F1} ms   p95 {times[calls * 95 / 100],6:F1} ms   {calls / seconds,6:F0} calls/s");
    }
}

// Keycloak gets a new key. How long does Payment refuse tokens that are signed with it?
async Task RotateAsync()
{
    var before = await ExchangedAsync();
    Console.WriteLine($"old key: {await SendAsync(HttpMethod.Post, RefundOnce, before)}");
    await AddKeyAsync();
    var after = await ExchangedAsync();
    var watch = Stopwatch.StartNew();
    for (var refused = 0; ; refused++)
    {
        var status = await SendAsync(HttpMethod.Post, RefundOnce, after);
        if (status == 200) { Console.WriteLine($"new key: accepted after {refused} refused requests and {watch.ElapsedMilliseconds} ms"); break; }
        if (watch.Elapsed > TimeSpan.FromSeconds(30)) { Console.WriteLine($"new key: still {status} after 30 seconds and {refused} requests"); break; }
        await Task.Delay(20);
    }
    Console.WriteLine($"old key again: {await SendAsync(HttpMethod.Post, RefundOnce, before)}");

    async Task<string> ExchangedAsync() => await OrderingTokens(new TokenCache()).OnBehalfOfAsync(await SignInAsync("nam"), "payment", "payments.refund", default);
}

// Stop Keycloak while this runs. Two callers: one whose token was exchanged before, and one new caller every second.
async Task WatchAsync()
{
    var known = await SignInAsync("nam");
    var fresh = new Queue<string>(await Task.WhenAll(Enumerable.Range(0, 60).Select(_ => SignInAsync("nam"))));
    string? last = null;
    Console.WriteLine("Watching for 60 seconds. In another terminal: docker compose stop keycloak");
    for (var watch = Stopwatch.StartNew(); fresh.TryDequeue(out var user); await Task.Delay(1000))
    {
        const string url = "http://localhost:5261/orders/SF-1002/refund";
        var line = $"known caller {await SendAsync(HttpMethod.Post, url, known)}, new caller {await SendAsync(HttpMethod.Post, url, user)}";
        if (line != last) Console.WriteLine($"{watch.Elapsed.TotalSeconds,5:F1} s  {last = line}");
    }
}

TokenClient OrderingTokens(TokenCache cache) => new(http, new AuthOptions(Authority, "ordering", "ordering", "ordering-dev-secret"), cache);

Task<string> SignInAsync(string user) => AskAsync(("grant_type", "password"), ("client_id", "shop-web"), ("client_secret", "shop-web-dev-secret"), ("username", user), ("password", "demo"));

async Task<string> AskAsync(params (string, string)[] fields) => await AskRealmAsync(Authority, fields);

async Task<string> AskRealmAsync(string realm, params (string, string)[] fields)
{
    var response = await http.PostAsync($"{realm}/protocol/openid-connect/token", new FormUrlEncodedContent(fields.Select(f => KeyValuePair.Create(f.Item1, f.Item2))));
    response.EnsureSuccessStatusCode();
    return (await response.Content.ReadFromJsonAsync<IssuedToken>())!.Value;
}

async Task<int> SendAsync(HttpMethod method, string url, string? token)
{
    using var request = new HttpRequestMessage(method, url);
    if (token is not null) request.Headers.Authorization = new("Bearer", token);
    using var response = await http.SendAsync(request);
    return (int)response.StatusCode;
}

async Task AddKeyAsync()
{
    const string admin = "http://localhost:21600/admin/realms/shopflow";
    var token = await AskRealmAsync("http://localhost:21600/realms/master", ("grant_type", "password"), ("client_id", "admin-cli"), ("username", "admin"), ("password", "admin"));
    http.DefaultRequestHeaders.Authorization = new("Bearer", token);
    var realm = await http.GetFromJsonAsync<JsonElement>(admin);
    var priority = 200 + (await http.GetFromJsonAsync<JsonElement>($"{admin}/components?type=org.keycloak.keys.KeyProvider")).GetArrayLength();
    var added = await http.PostAsJsonAsync($"{admin}/components", new
    {
        name = $"rsa-{priority}", providerId = "rsa-generated", providerType = "org.keycloak.keys.KeyProvider", parentId = realm.GetProperty("id").GetString(),
        config = new { priority = new[] { $"{priority}" }, enabled = new[] { "true" }, active = new[] { "true" }, algorithm = new[] { "RS256" } },
    });
    added.EnsureSuccessStatusCode();
    http.DefaultRequestHeaders.Authorization = null;
}

static void Show(string title, string token)
{
    var part = token.Split('.')[1].Replace('-', '+').Replace('_', '/');
    var claims = JsonSerializer.Deserialize<JsonElement>(Convert.FromBase64String(part.PadRight((part.Length + 3) / 4 * 4, '=')));
    Console.WriteLine(title);
    foreach (var name in (string[])["sub", "azp", "aud", "scope", "roles"])
        Console.WriteLine($"  {name,-6} {(claims.TryGetProperty(name, out var value) ? value.ToString() : "-")}");
}
