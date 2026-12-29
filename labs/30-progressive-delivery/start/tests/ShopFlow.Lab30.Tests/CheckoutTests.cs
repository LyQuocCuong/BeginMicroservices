using System.Diagnostics.Metrics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;

namespace ShopFlow.Lab30.Tests;

/// <summary>The service as the customers see it, without flagd and without a cluster.</summary>
public sealed class CheckoutTests : IDisposable
{
    private const string Card16 = "4111111111111111";
    private const string Card19 = "9704360000000000018";
    private readonly List<(string Outcome, long Number)> counted = [];
    private readonly MeterListener listener = new();

    public CheckoutTests()
    {
        listener.InstrumentPublished = (instrument, l) => { if (instrument.Name == "checkout.payments") l.EnableMeasurementEvents(instrument); };
        listener.SetMeasurementEventCallback<long>((_, number, tags, _) =>
        {
            foreach (var tag in tags)
                if (tag.Key == "outcome" && number > 0) lock (counted) counted.Add(((string)tag.Value!, number));
        });
        listener.Start();
    }

    private static HttpClient Shop(params (string Key, string Value)[] settings) =>
        new WebApplicationFactory<CheckoutApp>().WithWebHostBuilder(host => { host.UseSetting("Logging:LogLevel:Default", "Warning"); host.UseSetting("Logging:LogLevel:Microsoft.AspNetCore", "Warning"); foreach (var (key, value) in settings) host.UseSetting(key, value); }).CreateClient();

    private static async Task<string> Pay(HttpClient shop, string card)
    {
        var answer = await shop.PostAsJsonAsync("/checkout", new { customer = "c1", card, amount = 100 }, TestContext.Current.CancellationToken);
        answer.StatusCode.ShouldBe(HttpStatusCode.OK, "a refused card is a correct answer, not an error");
        return (await answer.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken)).GetProperty("reason").GetString() ?? "paid";
    }

    [Fact]
    public async Task Every_payment_is_counted_by_its_outcome()
    {
        var shop = Shop(("Release:ReplacesCardCheck", "true"));
        for (var i = 0; i < 20; i++) await Pay(shop, Card16);
        for (var i = 0; i < 5; i++) (await Pay(shop, Card19)).ShouldBe("card");
        counted.Sum(c => c.Number).ShouldBe(25);
        counted.Where(c => c.Outcome == "refused").Sum(c => c.Number).ShouldBeGreaterThanOrEqualTo(5, "HTTP says 200 to all of them, so somebody else has to count");
        counted.Where(c => c.Outcome == "paid").Sum(c => c.Number).ShouldBeGreaterThan(0);
    }

    [Fact]
    public async Task An_error_also_says_which_release_it_comes_from()
    {
        var shop = Shop(("Release:Name", "7"), ("Release:Crashes", "true"));
        HttpResponseMessage answer;
        do answer = await shop.PostAsJsonAsync("/checkout", new { customer = "c1", card = Card16, amount = 100 }, TestContext.Current.CancellationToken);
        while (answer.StatusCode != HttpStatusCode.InternalServerError);
        answer.Headers.GetValues("X-Release").ShouldBe(["7"]);
    }

    [Fact]
    public async Task Without_flagd_the_shop_starts_and_uses_what_worked_yesterday()
    {
        var shop = Shop(("Flagd:Host", "127.0.0.1"), ("Flagd:Port", "1"));
        for (var i = 0; i < 10; i++) (await Pay(shop, Card19)).ShouldNotBe("card");
        (await shop.GetStringAsync("/customers/c1/card-check", TestContext.Current.CancellationToken)).ShouldBe("current");
    }

    public void Dispose() => listener.Dispose();
}
