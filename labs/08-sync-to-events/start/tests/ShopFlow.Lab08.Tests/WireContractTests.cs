using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using RabbitMQ.Client;
using ShopFlow.Messaging;

namespace ShopFlow.Lab08.Tests;

/// <summary>The document is only worth something while a test proves that the real bytes match it.</summary>
public sealed class WireContractTests(Containers containers) : ShopTest(containers)
{
    private readonly AsyncApi _contract = AsyncApi.Load();

    [Fact]
    public async Task The_published_OrderPlaced_matches_the_document()
    {
        var wire = await ListenAsync("orderPlaced");
        var order = Request("SKU-015", 2);
        (await CheckoutAsync(order)).ShouldBe(HttpStatusCode.Created);

        var (json, contentType) = await NextAsync(wire);

        (await _contract.ProblemsAsync("OrderPlaced", json)).ShouldBeEmpty(json);
        contentType.ShouldBe(_contract.DefaultContentType);
        var cloudEvent = JsonNode.Parse(json)!;
        ((string)cloudEvent["source"]!).ShouldBe("ordering");
        ((Guid)cloudEvent["data"]!["orderId"]!).ShouldBe(order.OrderId);
        ((decimal)cloudEvent["data"]!["total"]!).ShouldBe(50);
    }

    [Fact]
    public async Task The_published_OrderCancelled_matches_the_document()
    {
        await StartAsync("payment");
        var wire = await ListenAsync("orderCancelled");
        (await CheckoutAsync(Request("SKU-001", 5_000))).ShouldBe(HttpStatusCode.Created);

        var (json, _) = await NextAsync(wire);

        (await _contract.ProblemsAsync("OrderCancelled", json)).ShouldBeEmpty(json);
    }

    [Fact]
    public async Task What_Catalog_publishes_is_what_Ordering_documented()
    {
        var wire = await ListenAsync("priceChanged");
        await Http.PutAsJsonAsync(Url("catalog", "/prices/SKU-001"), new { amount = 12.5m }, Ct);

        var (json, _) = await NextAsync(wire);

        (await _contract.ProblemsAsync("PriceChanged", json)).ShouldBeEmpty(json);
    }

    /// <summary>Exchange and routing key come from the document too: a wrong address means no message.</summary>
    private async Task<(IChannel Channel, string Queue)> ListenAsync(string channelName)
    {
        var (exchange, routingKey) = _contract.AddressOf(channelName);
        var channel = await BrokerAsync();
        var queue = (await channel.QueueDeclareAsync(cancellationToken: Ct)).QueueName;
        await channel.QueueBindAsync(queue, exchange, routingKey, cancellationToken: Ct);
        return (channel, queue);
    }

    private static async Task<(string Json, string? ContentType)> NextAsync((IChannel Channel, string Queue) wire)
    {
        BasicGetResult? message = null;
        await EventuallyAsync(async () => (message = await wire.Channel.BasicGetAsync(wire.Queue, autoAck: true, Ct)).ShouldNotBeNull());
        return (Encoding.UTF8.GetString(message!.Body.Span), message.BasicProperties.ContentType);
    }
}

/// <summary>No Docker: the document itself.</summary>
public sealed class AsyncApiDocumentTests
{
    private readonly AsyncApi _contract = AsyncApi.Load();

    [Fact]
    public void It_is_an_AsyncAPI_3_document_and_every_message_name_is_a_versioned_type()
    {
        _contract.Version.ShouldStartWith("3.");
        foreach (var message in (string[])["OrderPlaced", "OrderCancelled", "PaymentSettled", "PriceChanged", "PriceFeedHeartbeat"])
            ((string)_contract.Message(message)["name"]!).ShouldMatch(@"^com\.shopflow\.[a-z]+\.[a-z-]+\.v\d+$");
    }

    [Fact]
    public async Task The_example_of_OrderPlaced_obeys_its_own_schema() =>
        (await _contract.ProblemsAsync("OrderPlaced", _contract.Example("OrderPlaced").ToJsonString())).ShouldBeEmpty();

    [Fact]
    public void A_subscriber_can_read_the_example_without_Ordering_s_assembly()
    {
        var placed = _contract.Example("OrderPlaced")["data"].Deserialize<ShopFlow.Services.OrderPlaced>(ShopFlowMessaging.Json)!;

        placed.CustomerId.ShouldBe("C-1042");
        placed.Total.ShouldBe(placed.Lines.Sum(l => l.Quantity * l.UnitPrice));
    }
}
