namespace ShopFlow.Lab34.Tests;

public sealed class PageTests(GraphFixture graph)
{
    [Fact]
    public async Task The_order_page_comes_from_three_services()
    {
        var reply = await graph.RunAsync("web/OrderPage", new { orders = 10 });

        reply.Errors.ShouldBeEmpty();
        var orders = reply.Data!["myOrders"]!.AsArray();
        orders.Count.ShouldBe(10);
        var product = orders[0]!["lines"]![0]!["product"]!;
        var id = product["id"]!.GetValue<int>();
        product["name"]!.GetValue<string>().ShouldBe($"Product {id}");
        product["available"]!.GetValue<int>().ShouldBe(id * 13 % 200);
    }

    [Fact]
    public async Task Thirty_products_are_one_statement_and_not_thirty()
    {
        var reply = await graph.RunAsync("mobile/OrderList");

        reply.Data!["myOrders"]!.AsArray().SelectMany(order => order!["lines"]!.AsArray()).Count().ShouldBe(30);
        reply.Sql.Catalog.ShouldBe(1);
        reply.Sql.Ordering.ShouldBe(2);
    }

    [Fact]
    public async Task Inventory_answers_for_thirty_products_with_one_statement() =>
        (await graph.RunAsync("web/OrderPage", new { orders = 10 })).Sql.Inventory.ShouldBe(1);

    [Fact]
    public async Task Without_Catalog_the_customer_still_sees_the_orders()
    {
        graph.Down["Catalog"] = true;
        try
        {
            var reply = await graph.RunAsync("mobile/OrderList");

            reply.Errors.ShouldNotBeEmpty();
            reply.Data.ShouldNotBeNull("One service is down and the whole page is gone.");
            reply.Data["myOrders"]!.AsArray().Count.ShouldBe(10);
            reply.Data["myOrders"]![0]!["lines"]![0]!["product"].ShouldBeNull();
        }
        finally { graph.Down.Clear(); }
    }

    [Fact]
    public async Task Without_Inventory_only_the_stock_is_missing()
    {
        graph.Down["Inventory"] = true;
        try
        {
            var product = (await graph.RunAsync("web/ProductPage", new { id = 7 })).Data!["productById"]!;

            product["name"]!.GetValue<string>().ShouldBe("Product 7");
            product["available"].ShouldBeNull();
        }
        finally { graph.Down.Clear(); }
    }

    [Fact]
    public async Task Nobody_reads_the_order_of_somebody_else()
    {
        // Order 1 belongs to customer 2.
        const string query = "{ orderById(id: 1) { id status } }";

        (await graph.AskAsync(query, customer: 2)).Data!["orderById"]!["id"]!.GetValue<int>().ShouldBe(1);
        (await graph.AskAsync(query, customer: 3)).Data!["orderById"].ShouldBeNull();
        (await graph.AskAsync(query, customer: null)).Data!["orderById"].ShouldBeNull();
    }

    [Fact]
    public async Task Customers_who_ask_at_the_same_moment_get_their_own_orders()
    {
        var replies = await Task.WhenAll(Enumerable.Range(1, 40).Select(customer => graph.RunAsync("mobile/OrderList", customer: customer)));

        // Customer n has the orders n - 1, n + 1999, ...
        for (var i = 0; i < replies.Length; i++)
            replies[i].Data!["myOrders"]!.AsArray().ShouldAllBe(order => order!["id"]!.GetValue<int>() % 2000 == i);
    }
}
