using ShopFlow.FlashSale;
using ShopFlow.FlashSale.Desks;

namespace ShopFlow.Lab14.Tests;

public sealed class T3_RedisLockTests(Infrastructure infrastructure) : SaleTest(infrastructure)
{
    private static readonly TimeSpan Short = TimeSpan.FromMilliseconds(300);

    [Fact]
    public async Task Only_one_holder_and_a_higher_token_for_the_next()
    {
        var shop = await ReplicaAsync(DeskKind.RedisLock, s => s.LockWait = TimeSpan.Zero);
        var saleLock = shop.Get<SaleLock>();

        var first = (await saleLock.AcquireAsync(Ct)).ShouldNotBeNull();
        (await saleLock.AcquireAsync(Ct)).ShouldBeNull();
        await first.DisposeAsync();
        var second = (await saleLock.AcquireAsync(Ct)).ShouldNotBeNull();

        second.Token.ShouldBeGreaterThan(first.Token);
        (await shop.Redis.KeyTimeToLiveAsync(shop.Keys.Lock)).ShouldNotBeNull("a lock without a time limit stays forever when its holder dies");
    }

    [Fact]
    public async Task A_late_release_does_not_open_the_lock_of_somebody_else()
    {
        var shop = await ReplicaAsync(DeskKind.RedisLock, s => s.Lease = Short);
        var saleLock = shop.Get<SaleLock>();
        var late = (await saleLock.AcquireAsync(Ct)).ShouldNotBeNull();
        var current = await saleLock.AcquireAsync(Ct);          // succeeds as soon as the lease is over
        current.ShouldNotBeNull();
        var owner = await shop.Redis.StringGetAsync(shop.Keys.Lock);
        if (owner.IsNull) return;                               // a very slow machine: the second lease is over, too

        await late.DisposeAsync();
        (await shop.Redis.StringGetAsync(shop.Keys.Lock)).ShouldBe(owner);
    }

    [Fact]
    public async Task Sells_exactly_what_is_there()
    {
        Replica[] shops = [await ReplicaAsync(DeskKind.RedisLock), await ReplicaAsync(DeskKind.RedisLock)];
        var outcomes = await RushAsync(10, Enumerable.Range(1, 60).Select(i => (long)i), shops);

        var state = await shops[0].StateAsync();
        state.Purchases.ShouldBe(10);
        state.Stock.ShouldBe(0);
        outcomes.Count(o => o == BuyOutcome.Sold).ShouldBe(10);
    }

    /// <summary>Break and Fix: the same story twice, first without and then with a fencing token.</summary>
    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 1)]
    public async Task A_holder_who_sleeps_longer_than_the_lease(bool fencing, int purchases)
    {
        void Configure(SaleSettings s) { s.Lease = Short; s.Fencing = fencing; }
        var (first, second) = (await ReplicaAsync(DeskKind.RedisLock, Configure), await ReplicaAsync(DeskKind.RedisLock, Configure));
        await first.OpenAsync(1);

        first.Stop.At(SaleStep.BeforeWrite);
        var sleeper = first.BuyAsync(1);
        await first.Stop.ArrivedAsync(sleeper);                 // has the lock, has read "1 left", falls asleep
        (await second.BuyAsync(2)).ShouldBe(BuyOutcome.Sold);   // gets the lock when the lease is over
        first.Stop.Go();                                        // wakes up and believes that it still has the lock

        (await sleeper).ShouldBe(fencing ? BuyOutcome.Busy : BuyOutcome.Sold);
        (await first.StateAsync()).Purchases.ShouldBe(purchases);
    }

    /// <summary>The harder order: the sleeper wakes up after the new holder has read, but before it writes.</summary>
    [Fact]
    public async Task An_old_token_is_refused_even_before_the_new_holder_has_written()
    {
        void Configure(SaleSettings s) => s.Lease = Short;
        var (first, second) = (await ReplicaAsync(DeskKind.RedisLock, Configure), await ReplicaAsync(DeskKind.RedisLock, Configure));
        await first.OpenAsync(1);
        first.Stop.At(SaleStep.BeforeWrite);
        second.Stop.At(SaleStep.BeforeWrite);

        var old = first.BuyAsync(1);
        await first.Stop.ArrivedAsync(old);
        var current = second.BuyAsync(2);
        await second.Stop.ArrivedAsync(current);                // both have read "1 left"
        first.Stop.Go();
        (await old).ShouldBe(BuyOutcome.Busy);
        second.Stop.Go();
        (await current).ShouldBe(BuyOutcome.Sold);

        (await first.StateAsync()).Purchases.ShouldBe(1);
    }
}
