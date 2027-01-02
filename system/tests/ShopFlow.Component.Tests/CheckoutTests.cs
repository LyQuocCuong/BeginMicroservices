extern alias ordering;
using System.Collections.Concurrent;
using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using ordering::ShopFlow.Ordering;

namespace ShopFlow.Component.Tests;

/// <summary>Stock that is held for an order that never came (Lab 32): given back exactly when nobody can turn it into an order any more.</summary>
public sealed class CheckoutTests(Stores stores) : IAsyncLifetime
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly Clock _clock = new() { Now = new(2027, 1, 2, 9, 0, 0, TimeSpan.Zero) };
    private readonly FakeInventory _inventory = new();
    private NpgsqlDataSource _db = null!;
    private Checkouts _checkouts = null!;

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; }
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class FakeInventory : HttpMessageHandler
    {
        public ConcurrentQueue<Guid> Released { get; } = new();
        public bool Down { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (Down) throw new HttpRequestException("down");
            request.Method.ShouldBe(HttpMethod.Delete);
            Released.Enqueue(Guid.Parse(request.RequestUri!.Segments[^1]));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));
        }
    }

    public async ValueTask InitializeAsync()
    {
        _db = NpgsqlDataSource.Create(await stores.NewDatabaseAsync(Ct));
        _checkouts = new Checkouts(_db, _clock);
        await RunAsync(OrderStore.Schema + Checkouts.Schema);
    }

    public ValueTask DisposeAsync() => _db.DisposeAsync();

    [Fact]
    public async Task An_abandoned_checkout_gives_its_goods_back_once_and_not_too_early()
    {
        var order = Guid.NewGuid();
        (await _checkouts.BeginAsync(order, Ct)).ShouldBeTrue();

        _clock.Now += Checkouts.Patience - TimeSpan.FromSeconds(1);
        (await ReleaseAsync()).ShouldBe(0, "the customer may still come back");

        _clock.Now += TimeSpan.FromSeconds(2);
        (await ReleaseAsync()).ShouldBe(1);
        (await ReleaseAsync()).ShouldBe(0);
        _inventory.Released.ShouldBe([order]);
    }

    [Fact]
    public async Task A_repeated_request_starts_the_clock_again()
    {
        var order = Guid.NewGuid();
        await _checkouts.BeginAsync(order, Ct);
        _clock.Now += TimeSpan.FromMinutes(14);
        (await _checkouts.BeginAsync(order, Ct)).ShouldBeTrue();
        _clock.Now += TimeSpan.FromMinutes(14);
        (await ReleaseAsync()).ShouldBe(0);
    }

    [Fact]
    public async Task Inventory_is_down_and_nothing_is_forgotten()
    {
        var order = Guid.NewGuid();
        await _checkouts.BeginAsync(order, Ct);
        _clock.Now += TimeSpan.FromHours(1);
        _inventory.Down = true;
        await Should.ThrowAsync<HttpRequestException>(ReleaseAsync);

        // We could not ask, so we do not know. Until we do, nobody makes an order of it.
        (await _checkouts.BeginAsync(order, Ct)).ShouldBeFalse();
        await Should.ThrowAsync<CheckoutExpiredException>(() => SaveAsync(order));
        (await CountAsync("orders")).ShouldBe(0, "the order was rolled back with it");

        _inventory.Down = false;
        (await ReleaseAsync()).ShouldBe(1);
        (await CountAsync("checkouts")).ShouldBe(0);
    }

    [Fact]
    public async Task The_goods_of_a_real_order_are_never_given_back()
    {
        var order = Guid.NewGuid();
        await _checkouts.BeginAsync(order, Ct);
        await SaveAsync(order);
        (await CountAsync("checkouts")).ShouldBe(0);

        // A second request with the same key came a moment later, and died before it could tidy up.
        await _checkouts.BeginAsync(order, Ct);
        _clock.Now += TimeSpan.FromHours(1);
        (await ReleaseAsync()).ShouldBe(0);
        _inventory.Released.ShouldBeEmpty();
        (await CountAsync("checkouts")).ShouldBe(0);
    }

    /// <summary>The last second: the customer comes back while two pods clear up. For every checkout one side wins, and only one.</summary>
    [Fact]
    public async Task Either_the_order_or_the_release_but_never_both()
    {
        var orders = Enumerable.Range(0, 200).Select(_ => Guid.NewGuid()).ToArray();
        foreach (var order in orders) await _checkouts.BeginAsync(order, Ct);
        _clock.Now += TimeSpan.FromHours(1);

        var saved = new ConcurrentBag<Guid>();
        async Task CustomersAsync()
        {
            foreach (var order in orders.Reverse())
                try { await SaveAsync(order); saved.Add(order); } catch (CheckoutExpiredException) { }
        }
        await Task.WhenAll(CustomersAsync(), ReleaseAllAsync(), ReleaseAllAsync());

        saved.Intersect(_inventory.Released).ShouldBeEmpty();
        saved.Union(_inventory.Released).ShouldBe(orders, ignoreOrder: true);
        (await CountAsync("orders")).ShouldBe(saved.Count);
        (await CountAsync("checkouts")).ShouldBe(0);

        async Task ReleaseAllAsync() { while (await CountAsync("checkouts") > 0) await ReleaseAsync(); }
    }

    private async Task<int> ReleaseAsync()
    {
        await using var services = new ServiceCollection()
            .AddTransient(_ => new InventoryClient(new HttpClient(_inventory, disposeHandler: false) { BaseAddress = new("http://inventory") })).BuildServiceProvider();
        return await new AbandonedCheckouts(_checkouts, services.GetRequiredService<IServiceScopeFactory>(), _clock, NullLogger<AbandonedCheckouts>.Instance).ReleaseAsync(Ct);
    }

    /// <summary>The same two statements, in the same order, as in PlaceOrder.</summary>
    private async Task SaveAsync(Guid id)
    {
        await using var connection = await _db.OpenConnectionAsync(Ct);
        await using var tx = await connection.BeginTransactionAsync(Ct);
        (await OrderStore.InsertAsync(tx, new Order(id, 1, "lan", Order.Pending, 1, [], _clock.Now), new IdempotencyKey("lan", id.ToString(), []), Ct)).ShouldBeTrue();
        await Checkouts.EndAsync(tx, id, Ct);
        await tx.CommitAsync(Ct);
    }

    private async Task<long> CountAsync(string table)
    {
        await using var command = _db.CreateCommand($"SELECT count(*) FROM {table}");
        return (long)(await command.ExecuteScalarAsync(Ct))!;
    }

    private async Task RunAsync(string sql)
    {
        await using var command = _db.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(Ct);
    }
}
