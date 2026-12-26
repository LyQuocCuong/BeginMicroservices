using ShopFlow.FlashSale;

namespace ShopFlow.Lab14.Tests;

public sealed class T7_WaitingRoomTests(Infrastructure infrastructure) : SaleTest(infrastructure)
{
    private async Task<(Replica Shop, WaitingRoom Room)> OpenAsync()
    {
        var shop = await ReplicaAsync(DeskKind.RedisLua, s => { s.WaitingRoom = true; s.AdmitPerSecond = 10; s.PassKey = "only-for-this-test"; });
        await shop.OpenAsync(100);
        return (shop, shop.Get<WaitingRoom>());
    }

    [Fact]
    public async Task The_door_lets_a_fixed_number_per_second_through()
    {
        var (_, room) = await OpenAsync();
        for (var customer = 1; customer <= 25; customer++) (await room.AskAsync(customer)).Pass.ShouldBeNull();

        Clock.Advance(TimeSpan.FromSeconds(1));
        (await room.AskAsync(10)).Pass.ShouldNotBeNull();
        var eleventh = await room.AskAsync(11);
        (eleventh.Number, eleventh.Ahead, eleventh.Pass).ShouldBe((11, 1, (string?)null));

        Clock.Advance(TimeSpan.FromSeconds(1));
        (await room.AskAsync(11)).Pass.ShouldNotBeNull();
    }

    [Fact]
    public async Task Pressing_F5_does_not_change_the_number()
    {
        var (_, room) = await OpenAsync();
        await room.AskAsync(1);
        await room.AskAsync(2);
        (await room.AskAsync(1)).Number.ShouldBe(1);
        (await room.AskAsync(3)).Number.ShouldBe(3);
    }

    [Fact]
    public async Task A_pass_is_personal_and_ends()
    {
        var (_, room) = await OpenAsync();
        await room.AskAsync(1);
        Clock.Advance(TimeSpan.FromSeconds(1));
        var pass = (await room.AskAsync(1)).Pass.ShouldNotBeNull();

        room.IsValid(pass, 1).ShouldBeTrue();
        room.IsValid(pass, 2).ShouldBeFalse();
        room.IsValid(null, 1).ShouldBeFalse();
        room.IsValid("9999999999.AAAA", 1).ShouldBeFalse();
        var parts = pass.Split('.');
        room.IsValid($"{long.Parse(parts[0]) + 3600}.{parts[1]}", 1).ShouldBeFalse("a longer life needs a new signature");

        Clock.Advance(TimeSpan.FromMinutes(3));
        room.IsValid(pass, 1).ShouldBeFalse();
    }

    [Fact]
    public async Task Sold_out_sends_everybody_home()
    {
        var (_, room) = await OpenAsync();
        await room.AskAsync(1);
        await room.SoldOutAsync();
        var place = await room.AskAsync(1);
        (place.SoldOut, place.Pass).ShouldBe((true, (string?)null));
    }
}
