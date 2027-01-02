using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace ShopFlow.Web.Bff;

/// <summary>
/// The way it is done today: one endpoint for each screen, written by hand. Three of the 60 are here. This is good code (one call
/// with many ids, calls side by side), so the comparison with the graph is fair.
/// </summary>
public static class BffApp
{
    private const string Customer = "X-Customer-Id";

    public static WebApplication Build(string[] args, Action<WebApplicationBuilder>? configure = null)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning).AddFilter("System.Net.Http", LogLevel.Warning);
        configure?.Invoke(builder);
        foreach (var (name, port) in new[] { ("catalog", 5341), ("ordering", 5342), ("inventory", 5343) })
            builder.Services.AddHttpClient(name, http => http.BaseAddress = new(builder.Configuration[$"Services:{name}"] ?? $"http://localhost:{port}"));

        var app = builder.Build();
        app.MapGet("/health", () => "ok");

        app.MapGet("/web/order-page", async (HttpContext context, IHttpClientFactory http, CancellationToken ct) =>
        {
            var orders = await OrdersAsync(context, http, ct);
            var ids = IdsOf(orders);
            var products = ProductsAsync(http, ids, ct);
            var stock = http.CreateClient("inventory").GetFromJsonAsync<Stock[]>($"/api/stock?{ids}", ct);
            await Task.WhenAll(products, stock);
            var names = products.Result.ToDictionary(product => product.Id);
            var available = stock.Result!.ToDictionary(row => row.ProductId, row => row.Available);
            return orders.Select(order => new
            {
                order.Id, order.PlacedAt, order.Status,
                lines = order.Lines.Select(line => new
                {
                    line.Quantity, line.UnitPrice,
                    product = new { id = line.ProductId, names[line.ProductId].Name, available = available[line.ProductId] },
                }),
            });
        });

        // The same page for the phone. Nearly the same.
        app.MapGet("/mobile/order-list", async (HttpContext context, IHttpClientFactory http, CancellationToken ct) =>
        {
            var orders = await OrdersAsync(context, http, ct);
            var names = (await ProductsAsync(http, IdsOf(orders), ct)).ToDictionary(product => product.Id);
            return orders.Select(order => new { order.Id, order.Status, lines = order.Lines.Select(line => new { product = new { names[line.ProductId].Name } }) });
        });

        // And for the kiosk, and for the partner, and for the new order page that is tested with 5 % of the customers...
        return app;
    }

    private static async Task<Order[]> OrdersAsync(HttpContext context, IHttpClientFactory http, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/orders?first=10");
        request.Headers.Add(Customer, context.Request.Headers[Customer].ToString());
        using var response = (await http.CreateClient("ordering").SendAsync(request, ct)).EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<Order[]>(ct))!;
    }

    private static async Task<Product[]> ProductsAsync(IHttpClientFactory http, string ids, CancellationToken ct) =>
        (await http.CreateClient("catalog").GetFromJsonAsync<Product[]>($"/api/products?{ids}", ct))!;

    private static string IdsOf(Order[] orders) => string.Join('&', orders.SelectMany(order => order.Lines).Select(line => line.ProductId).Distinct().Select(id => $"id={id}"));

    private sealed record Order(int Id, DateTime PlacedAt, string Status, Line[] Lines);
    private sealed record Line([property: JsonRequired] int ProductId, int Quantity, decimal UnitPrice);
    private sealed record Product(int Id, string Name);
    private sealed record Stock(int ProductId, int Available);
}
