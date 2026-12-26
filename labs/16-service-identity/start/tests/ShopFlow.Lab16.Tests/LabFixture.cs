using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using ShopFlow.Lab16.Tests;
using ShopFlow.Ordering;
using ShopFlow.Payment;

[assembly: AssemblyFixture(typeof(LabFixture))]

namespace ShopFlow.Lab16.Tests;

/// <summary>A real Keycloak with the realm of this lab, and the two services in this process, talking to each other.</summary>
public sealed class LabFixture : IAsyncLifetime
{
    private readonly IContainer _keycloak = new ContainerBuilder("quay.io/keycloak/keycloak:26.8.4")
        .WithCommand("start-dev", "--import-realm")
        .WithEnvironment("KC_BOOTSTRAP_ADMIN_USERNAME", "admin").WithEnvironment("KC_BOOTSTRAP_ADMIN_PASSWORD", "admin")
        .WithResourceMapping(FilePath.Of("shopflow-realm.json"), DirectoryPath.Of("/opt/keycloak/data/import/"))
        .WithPortBinding(8080, assignRandomHostPort: true)
        .WithCreateParameterModifier(p => p.HostConfig!.Memory = 1024L * 1024 * 1024)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(r => r.ForPort(8080).ForPath("/realms/shopflow/.well-known/openid-configuration")))
        .Build();

    private string Root => $"http://localhost:{_keycloak.GetMappedPublicPort(8080)}";
    public string Authority => $"{Root}/realms/shopflow";
    public HttpClient Web { get; } = new();
    public WebApplicationFactory<PaymentBook> Payment { get; private set; } = null!;
    public WebApplicationFactory<PaymentClient> Ordering { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        await _keycloak.StartAsync();
        Payment = new WebApplicationFactory<PaymentBook>().WithWebHostBuilder(host => host.UseSetting("Auth:Authority", Authority));
        Ordering = OrderingThatCalls(Payment.Server.CreateHandler);
    }

    public WebApplicationFactory<PaymentClient> OrderingThatCalls(Func<HttpMessageHandler> payment, string? authority = null) =>
        new WebApplicationFactory<PaymentClient>().WithWebHostBuilder(host => host
            .UseSetting("Auth:Authority", authority ?? Authority)
            .ConfigureTestServices(services => services.AddHttpClient<PaymentClient>().ConfigurePrimaryHttpMessageHandler(payment)));

    /// <summary>What the browser would get after the sign-in. The password grant is for labs and tests only.</summary>
    public Task<string> SignInAsync(string user) => AskAsync(Authority, ("grant_type", "password"), ("client_id", "shop-web"),
        ("client_secret", "shop-web-dev-secret"), ("username", user), ("password", "demo"));

    public Task<string> TokenOfServiceAsync(string client, string scope) => AskAsync(Authority, ("grant_type", "client_credentials"),
        ("client_id", client), ("client_secret", $"{client}-dev-secret"), ("scope", scope));

    /// <summary>An administrator ends the session of a user. The access token is a signed paper and stays valid until it expires.</summary>
    public async Task EndSessionAsync(string userToken)
    {
        var admin = await AskAsync($"{Root}/realms/master", ("grant_type", "password"), ("client_id", "admin-cli"), ("username", "admin"), ("password", "admin"));
        using var request = new HttpRequestMessage(HttpMethod.Delete, $"{Root}/admin/realms/shopflow/sessions/{Claims.Of(userToken).Text("sid")}");
        request.Headers.Authorization = new("Bearer", admin);
        (await Web.SendAsync(request)).EnsureSuccessStatusCode();
    }

    private async Task<string> AskAsync(string realm, params (string, string)[] fields)
    {
        var response = await Web.PostAsync($"{realm}/protocol/openid-connect/token", new FormUrlEncodedContent(fields.Select(f => KeyValuePair.Create(f.Item1, f.Item2))));
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("access_token").GetString()!;
    }

    public async ValueTask DisposeAsync()
    {
        await Ordering.DisposeAsync();
        await Payment.DisposeAsync();
        await _keycloak.DisposeAsync();
    }
}

public static class Requests
{
    public static async Task<HttpResponseMessage> SendAsync(this HttpClient http, HttpMethod method, string path, string? token)
    {
        using var request = new HttpRequestMessage(method, path);
        if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await http.SendAsync(request, TestContext.Current.CancellationToken);
    }
}

/// <summary>The inside of a token, without checking it: only for looking.</summary>
public sealed record Claims(JsonElement Json)
{
    public static Claims Of(string token)
    {
        var part = token.Split('.')[1].Replace('-', '+').Replace('_', '/');
        return new(JsonSerializer.Deserialize<JsonElement>(Convert.FromBase64String(part.PadRight((part.Length + 3) / 4 * 4, '='))));
    }

    public string Text(string name) => Json.GetProperty(name).GetString()!;
    public long Number(string name) => Json.GetProperty(name).GetInt64();
    public string[] List(string name) => !Json.TryGetProperty(name, out var value) ? []
        : value.ValueKind == JsonValueKind.Array ? [.. value.EnumerateArray().Select(v => v.GetString()!)] : [value.GetString()!];
}
