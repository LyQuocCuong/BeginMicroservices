using System.Net;

namespace ShopFlow.Lab04.Tests;

public sealed class PagingTests(PostgresFixture postgres) : IAsyncLifetime
{
    private readonly OrderingApi _api = new(postgres);

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;
    public ValueTask DisposeAsync() => _api.DisposeAsync();

    private static async Task<(List<string> Ids, string? Next)> CursorPageAsync(Phone phone, string? cursor, int limit)
    {
        using var response = await phone.GetAsync($"/v2/orders?limit={limit}" + (cursor is null ? "" : $"&cursor={cursor}"));
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var page = await response.JsonAsync();
        return (page.GetProperty("items").EnumerateArray().Select(o => o.GetProperty("id").GetString()!).ToList(), page.GetProperty("nextCursor").GetString());
    }

    private static async Task<List<string>> NumberedPageAsync(Phone phone, int page, int size) =>
        (await (await phone.GetAsync($"/v1/orders?page={page}&size={size}")).JsonAsync()).EnumerateArray().Select(o => o.GetProperty("id").GetString()!).ToList();

    [Fact]
    public async Task Page_numbers_show_an_order_twice_when_a_new_one_arrives()
    {
        var phone = new Phone(_api);
        await phone.SeedAsync(10);
        var first = await NumberedPageAsync(phone, page: 1, size: 5);

        (await phone.OrderAsync(key: null, version: "v1")).EnsureSuccessStatusCode();
        var second = await NumberedPageAsync(phone, page: 2, size: 5);

        first.Intersect(second).Count().ShouldBe(1, "everything moved down by one, so the last order of page 1 is also the first of page 2");
    }

    [Fact]
    public async Task A_cursor_shows_every_order_once_while_new_ones_arrive()
    {
        var phone = new Phone(_api);
        await phone.SeedAsync(23);
        var (before, _) = await CursorPageAsync(phone, null, 100);

        var seen = new List<string>();
        string? cursor = null;
        do
        {
            var (ids, next) = await CursorPageAsync(phone, cursor, 5);
            seen.AddRange(ids);
            (await phone.OrderAsync(key: null, version: "v1")).EnsureSuccessStatusCode();
            cursor = next;
        }
        while (cursor is not null);

        seen.ShouldBe(before);
    }

    [Fact]
    public async Task Orders_of_the_same_moment_are_not_skipped()
    {
        var phone = new Phone(_api);
        await phone.SeedAsync(9, sameMoment: true);

        var (first, next) = await CursorPageAsync(phone, null, 4);
        var (second, last) = await CursorPageAsync(phone, next, 4);
        var (third, none) = await CursorPageAsync(phone, last, 4);

        first.Concat(second).Concat(third).Distinct().Count().ShouldBe(9);
        none.ShouldBeNull();
    }

    [Fact]
    public async Task A_full_last_page_does_not_promise_another_one()
    {
        var phone = new Phone(_api);
        await phone.SeedAsync(4);

        var (ids, next) = await CursorPageAsync(phone, null, 4);

        ids.Count.ShouldBe(4);
        next.ShouldBeNull();
    }

    [Theory, InlineData("nonsense"), InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA"), InlineData("%27%20OR%201=1")]
    public async Task A_cursor_we_did_not_make_is_refused(string cursor)
    {
        using var response = await new Phone(_api).GetAsync($"/v2/orders?cursor={cursor}");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await response.ProblemTypeAsync()).ShouldBe("cursor-invalid");
    }
}
