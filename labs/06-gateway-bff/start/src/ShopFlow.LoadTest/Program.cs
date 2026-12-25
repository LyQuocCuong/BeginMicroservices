using ShopFlow.LoadTest;

// ShopFlow.LoadTest <scenario> <gateway,gateway,...>
var gateways = args.ElementAtOrDefault(1)?.Split(',') ?? ["http://localhost:5160"];
const string Partner = "demo-key-acme", Storefront = "demo-key-storefront";
const string Page = "/web/orders/{id}", OrderApi = "/api/orders/{id}", ProductApi = "/api/products?skus=SKU-001";
const string Catalog = "http://localhost:5165", Shipping = "http://localhost:5166";

await Warmup();
switch (args.FirstOrDefault())
{
    case "limit":      // how much gets through when acme, allowed 100 per second, sends 500?
        const int seconds = 10;
        var answers = await Load.RunAsync(gateways, ProductApi, Partner, 500, seconds);
        Console.WriteLine($"acme sent 500/s for {seconds} s through {gateways.Length} gateway(s), its limit is 100/s");
        foreach (var gateway in answers.GroupBy(a => a.Gateway).OrderBy(g => g.Key))
            Console.WriteLine($"  gateway {gateway.Key + 1}: {gateway.Count(a => a.Status == 200) / (double)seconds,6:F1}/s accepted");
        Console.WriteLine($"  total    : {answers.Count(a => a.Status == 200) / (double)seconds,6:F1}/s accepted, "
            + $"{answers.Count(a => a.Status == 429)} x 429, {answers.Count(a => a.Status is not (200 or 429))} other");
        break;

    case "noisy":      // what do shop customers feel while acme sends 500 per second?
        Print("shop, acme quiet", await Load.RunAsync(gateways, Page, Storefront, 50, 10));
        var acme = Load.RunAsync(gateways, OrderApi, Partner, 500, 10);
        Print("shop, acme 500/s", await Load.RunAsync(gateways, Page, Storefront, 50, 10));
        Print("acme itself", await acme);
        break;

    case "capacity":   // how many orders per second can Ordering read at all?
        var burst = System.Diagnostics.Stopwatch.StartNew();
        var all = await Load.RunAsync(gateways, OrderApi, Storefront, 2000, 1);
        Console.WriteLine($"Ordering answered {all.Count(a => a.Status == 200)} requests in {burst.Elapsed.TotalSeconds:F1} s: "
            + $"{all.Count(a => a.Status == 200) / burst.Elapsed.TotalSeconds:F0}/s");
        break;

    case "partial":    // the order page while another service is broken
        foreach (var (label, service, mode) in new[]
                 { ("all services fine", Shipping, "ok"), ("Shipping answers 500", Shipping, "fail"), ("Shipping takes 5 s", Shipping, "slow"), ("Catalog takes 5 s", Catalog, "slow") })
        {
            await Load.PostAsync($"{service}/chaos/{mode}");
            try { Print(label, await Load.RunAsync(gateways, Page, Storefront, 20, 5)); }
            finally { await Load.PostAsync($"{service}/chaos/ok"); }
        }
        break;

    case "cost":       // what does the extra hop cost? Catalog answers from memory, so the hop is nearly all there is.
        for (var round = 0; round < 3; round++)
        {
            Print("directly to Catalog", await Load.RunAsync([Catalog], "/products?skus=SKU-001", null, 200, 5));
            Print("through the gateway", await Load.RunAsync(gateways, ProductApi, Storefront, 200, 5));
        }
        break;

    default: Console.WriteLine("scenario: limit | noisy | capacity | partial | cost"); return 1;
}
return 0;

async Task Warmup()
{
    await Load.RunAsync(gateways, Page, Storefront, 50, 2);
    await Load.RunAsync(gateways, ProductApi, Storefront, 100, 1);
    await Task.Delay(1500);   // let the counters of the warm-up expire
}

static void Print(string label, Answer[] answers)
{
    var ok = answers.Where(a => a.Status == 200).Select(a => a.Ms).Order().ToArray();
    string At(double p) => ok.Length == 0 ? "-" : $"{ok[(int)Math.Min(ok.Length - 1, ok.Length * p)]:F1}";
    Console.WriteLine($"  {label,-22} {answers.Length,5} sent | 200: {ok.Length,5} (partial {answers.Count(a => a.Partial),3}) | 429: "
        + $"{answers.Count(a => a.Status == 429),5} | failed: {answers.Count(a => a.Status is not (200 or 429)),4} | p50 {At(.5),7} ms | p99 {At(.99),7} ms");
}
