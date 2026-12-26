using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Microsoft.AspNetCore.Builder;
using Npgsql;
using ShopFlow.ByHand;
using ShopFlow.Fulfilment;
using ShopFlow.Lab15.Tests;
using ShopFlow.Shop;
using Temporalio.Api.Enums.V1;
using Temporalio.Client;
using Temporalio.Worker;
using Testcontainers.PostgreSql;

[assembly: AssemblyFixture(typeof(LabFixture))]

namespace ShopFlow.Lab15.Tests;

/// <summary>One Temporal development server and one PostgreSQL for all tests. Every test has its own shop and its own task queue.</summary>
public sealed class LabFixture : IAsyncLifetime
{
    private readonly IContainer _temporal = new ContainerBuilder("temporalio/temporal:1.11.0")
        .WithCommand("server", "start-dev", "--ip", "0.0.0.0", "--headless", "--log-level", "error")
        .WithPortBinding(7233, true)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilCommandIsCompleted("temporal", "operator", "cluster", "health"))
        .Build();
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17-alpine").Build();

    public ITemporalClient Temporal { get; private set; } = null!;
    public NpgsqlDataSource Database { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        await Task.WhenAll(_temporal.StartAsync(), _postgres.StartAsync());
        Temporal = await TemporalClient.ConnectAsync(new($"{_temporal.Hostname}:{_temporal.GetMappedPublicPort(7233)}"));
        Database = NpgsqlDataSource.Create(_postgres.GetConnectionString());
        await new HandStore(Database).CreateSchemaAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await Database.DisposeAsync();
        await Task.WhenAll(_temporal.DisposeAsync().AsTask(), _postgres.DisposeAsync().AsTask());
    }
}

public abstract class FulfilmentTest(LabFixture lab) : IAsyncLifetime
{
    protected static readonly FulfilmentPolicy Patient = new(TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(10), TimeSpan.FromSeconds(5));

    private readonly string _queue = $"test-{Guid.NewGuid():N}";
    private WebApplication _host = null!;
    protected HttpClient Http { get; private set; } = null!;
    protected ShopClient Shop { get; private set; } = null!;
    protected Books Books { get; private set; } = null!;
    protected FulfilmentDesk Desk { get; private set; } = null!;
    protected LabFixture Lab => lab;

    public async ValueTask InitializeAsync()
    {
        _host = ShopHost.Build([], "http://127.0.0.1:0");
        await _host.StartAsync();
        Http = new() { BaseAddress = new(_host.Urls.First()), Timeout = TimeSpan.FromSeconds(5) };
        Shop = new(Http);
        Books = (Books)_host.Services.GetService(typeof(Books))!;
        Desk = new(lab.Temporal, _queue);
    }

    public async ValueTask DisposeAsync()
    {
        Http.Dispose();
        await _host.DisposeAsync();
        GC.SuppressFinalize(this);
    }

    protected static FulfilmentOrder Order(string kind = "ok", int months = 0, FulfilmentPolicy? policy = null) =>
        new($"SO-{kind}-{Guid.NewGuid():N}", "PHONE", 1, 500m, months, policy ?? Patient);

    /// <summary>A worker with this release of the process, for as long as <paramref name="work"/> runs.</summary>
    protected async Task<T> WithWorkerAsync<TWorkflow, T>(Func<Task<T>> work)
    {
        using var worker = new TemporalWorker(lab.Temporal, new TemporalWorkerOptions(_queue).AddWorkflow<TWorkflow>().AddAllActivities(new FulfilmentActivities(Shop)));
        return await worker.ExecuteAsync(work, TestContext.Current.CancellationToken);
    }

    protected Task<T> WithWorkerAsync<T>(Func<Task<T>> work) => WithWorkerAsync<FulfilmentWorkflow, T>(work);

    protected Task WithWorkerAsync(Func<Task> work) => WithWorkerAsync(async () => { await work(); return 0; });

    protected Task<FulfilmentResult> RunAsync(FulfilmentOrder order) => WithWorkerAsync(async () =>
    {
        await Desk.StartAsync(order);
        return await Desk.ResultAsync(order.OrderId).WaitAsync(TimeSpan.FromSeconds(40));
    });

    protected Task UntilAsync(FulfilmentOrder order, Stage stage) => UntilAsync(async () =>
    {
        if ((await Desk.StatusAsync(order.OrderId)).Stage == stage) return true;
        var status = (await Desk.Handle(order.OrderId).DescribeAsync()).Status;
        return status == WorkflowExecutionStatus.Running ? false : throw new InvalidOperationException($"The process ended ({status}) and never was in stage {stage}");
    }, $"{order.OrderId} is in stage {stage}");

    protected static async Task UntilAsync(Func<Task<bool>> condition, string what)
    {
        var end = DateTime.UtcNow.AddSeconds(30);
        while (!await condition())
        {
            if (DateTime.UtcNow > end) throw new TimeoutException($"Not within 30 s: {what}");
            await Task.Delay(50);
        }
    }
}
