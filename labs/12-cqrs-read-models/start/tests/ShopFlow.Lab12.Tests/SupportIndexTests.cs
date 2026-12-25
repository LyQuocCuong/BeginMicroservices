using System.Text;
using ShopFlow.ReadModels;

namespace ShopFlow.Lab12.Tests;

public class SupportIndexTests(Backends backends) : ReadModelTest(backends)
{
    private async Task<IEnumerable<string>> SearchAsync(string generation, string text) =>
        (await Models.Index(generation).SearchAsync(text, throughAlias: false, ct: Ct)).Select(h => h.OrderId);

    [Fact]
    public async Task Support_finds_a_phone_number_however_the_customer_says_it()
    {
        await SaveAsync("v1", await EventsAsync(Some.Order("SO-1", customer: 1), Some.Order("SO-77", customer: 77)));

        foreach (var typed in new[] { "0900000077", "+84 900 000 077", "0900-000-077", "0077" }) (await SearchAsync("v1", typed)).ShouldBe(["SO-77"], typed);
    }

    [Theory]
    [InlineData("nguyen")]
    [InlineData("nguyen thi anh")]
    [InlineData("NGUYEN ANH")]
    [InlineData("Nguyễn Thị Ánh")]
    public async Task Names_are_found_without_accents(string typed)
    {
        await SaveAsync("v2", await EventsAsync(Some.Order("SO-1", customer: 1), Some.Order("SO-2", customer: 2)));      // 1 = Nguyễn Thị Ánh, 2 = Trần Thị Ánh

        (await SearchAsync("v2", typed)).ShouldBe(["SO-1"]);
        (await SearchAsync("v2", typed.Normalize(NormalizationForm.FormD))).ShouldBe(["SO-1"]);      // the way macOS may write it
    }

    [Fact]
    public async Task The_letter_d_with_a_stroke_counts_as_d()
    {
        await SaveAsync("v2", await EventsAsync(Some.Order("SO-6", customer: 6)));      // Đặng Thị Ánh
        (await SearchAsync("v2", "dang")).ShouldBe(["SO-6"]);
    }

    [Fact]
    public async Task The_first_generation_does_not_know_names_without_accents()
    {
        await SaveAsync("v1", await EventsAsync(Some.Order("SO-1")));

        (await SearchAsync("v1", "nguyen")).ShouldBeEmpty();        // the reason for v2: an analyzer cannot be changed in an existing index
        (await SearchAsync("v1", "Nguyễn")).ShouldBe(["SO-1"]);
    }

    [Fact]
    public async Task A_late_write_does_not_overwrite_a_newer_document()
    {
        var events = await EventsAsync(Some.Order("SO-1"));
        await Models.CreateAsync("v1", Ct);
        var older = await Models.Store("v1").SaveAsync([events[0]], Ct);
        var newer = await Models.Store("v1").SaveAsync([events[1], events[2]], Ct);

        var index = Models.Index("v1");
        await index.SaveAsync(newer, Ct);
        await index.SaveAsync(newer, Ct);           // the same one again is fine
        await index.SaveAsync(older, Ct);           // for example a retry of a consumer that was too slow
        await index.RefreshAsync(Ct);

        (await index.SearchAsync("0900000001", throughAlias: false, ct: Ct)).Single().Status.ShouldBe("Shipped");
    }
}
