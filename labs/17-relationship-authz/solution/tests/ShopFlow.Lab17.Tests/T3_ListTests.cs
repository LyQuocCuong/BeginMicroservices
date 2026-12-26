using System.Net;
using ShopFlow.Access;
using ShopFlow.Ordering;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace ShopFlow.Lab17.Tests;

/// <summary>TODO 3: a list shows exactly what a check allows, and every page is full.</summary>
public sealed class T3_ListTests(LabFixture lab)
{
    [Theory]
    [InlineData("quan")]
    [InlineData("phuong")]
    [InlineData("ha")]
    [InlineData("minh")]
    [InlineData("son")]
    [InlineData("dai")]
    [InlineData("stranger")]
    public async Task List_and_check_agree(string user)
    {
        // The filter in SQL repeats a part of the model ("through the warehouse or through the dealer"). This test notices when they drift apart.
        const long from = 1340, to = 1360;
        var listed = (await lab.Ordering.ListAsync(user, $"?before={to}&take=100")).Select(o => o.Id).Where(id => id >= from).ToHashSet();
        for (var id = from; id < to; id++)
            (await lab.Ordering.SeeAsync(user, id) == HttpStatusCode.OK).ShouldBe(listed.Contains(id), $"{user} and order {id}");
    }

    [Theory]
    [InlineData("ha", 20)]
    [InlineData("dai", 20)]     // 1 order in 451: a page that is filtered afterwards would be empty
    [InlineData("stranger", 0)]
    public async Task Every_page_is_full_and_nothing_is_missing(string user, int size)
    {
        var first = await lab.Ordering.ListAsync(user, "?take=20");
        first.Length.ShouldBe(size);
        if (size == 0) return;
        var second = await lab.Ordering.ListAsync(user, $"?take=20&before={first[^1].Id}");
        var both = await lab.Ordering.ListAsync(user, "?take=40");
        first.Concat(second).Select(o => o.Id).ShouldBe(both.Select(o => o.Id));
    }

    [Fact]
    public async Task A_list_that_may_be_cut_off_is_no_list()
    {
        var options = new AccessOptions { ApiUrl = lab.ApiUrl, ListLimit = 5 };     // quan sees all five warehouses
        var access = new AccessClient(lab.Ordering.Services.GetRequiredService<IHttpClientFactory>(), TimeProvider.System, Options.Create(options));
        (await access.ListAsync("user:ha", "can_view_orders", "warehouse", exact: false, TestContext.Current.CancellationToken)).ShouldBe(["warehouse:hanoi"]);
        await Should.ThrowAsync<InvalidOperationException>(() => access.ListAsync("user:quan", "can_view_orders", "warehouse", exact: false, TestContext.Current.CancellationToken));
    }
}
