using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;
using Xunit.Sdk;
using Xunit.v3;

[assembly: Parallelization(Mode = ParallelMode.None)]      // two of the tests measure the memory of this process

namespace ShopFlow.Lab23.Tests;

public sealed class ShopFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17-alpine").WithDatabase("shop").Build();

    public async ValueTask InitializeAsync() => await _postgres.StartAsync();
    public async ValueTask DisposeAsync() => await _postgres.DisposeAsync();

    public WebApplicationFactory<Program> Start(string release, HttpMessageHandler? reviews = null) => new WebApplicationFactory<Program>().WithWebHostBuilder(web =>
    {
        web.UseSetting("RELEASE", release);
        web.UseSetting("FEED_PER_SECOND", "0");
        web.UseSetting("ConnectionStrings:Shop", $"{_postgres.GetConnectionString()};Maximum Pool Size=20;Timeout=2");
        if (reviews is not null) web.ConfigureServices(s => s.ConfigureHttpClientDefaults(c => c.ConfigurePrimaryHttpMessageHandler(() => reviews)));
    });
}

/// <summary>The other team's service. It answers when `until` is done.</summary>
public sealed class Reviews(Task until) : HttpMessageHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        await until.WaitAsync(ct);
        return new() { Content = new StringContent("4") };
    }
}
