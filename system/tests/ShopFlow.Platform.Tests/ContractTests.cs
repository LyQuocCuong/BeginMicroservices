using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using ShopFlow.Messaging;
using ShopFlow.Tests;
using Wolverine.Attributes;

namespace ShopFlow.Platform.Tests;

/// <summary>Every service has its own copy of the events. This is what keeps the copies honest.</summary>
public sealed class ContractTests
{
    private static readonly JsonObject Messages = (JsonObject)ContractFile.Load()["components"]!["messages"]!;

    public static TheoryData<Type> Copies => [.. new[] { typeof(Ordering.OrderStore), typeof(Payment.PaymentStore), typeof(Inventory.StockStore), typeof(Notification.NotificationStore),
            typeof(Fulfilment.FulfilmentDesk) }
        .SelectMany(marker => marker.Assembly.GetExportedTypes())
        .Where(type => type.GetCustomAttribute<MessageIdentityAttribute>() is not null)];

    [Fact]
    public void Five_services_declare_ten_copies() => Copies.Count.ShouldBe(10);

    /// <summary>The type exists in the document, and every property of the copy is filled from the documented example.</summary>
    [Theory, MemberData(nameof(Copies))]
    public void A_copy_can_read_the_documented_example(Type copy)
    {
        var name = copy.GetCustomAttribute<MessageIdentityAttribute>()!.Alias!;
        AllFilled(Example(name)["data"].Deserialize(copy, ServiceMessaging.Json).ShouldNotBeNull());
    }

    /// <summary>Not a Wolverine message: OrderHistory reads the log by itself.</summary>
    [Fact]
    public void The_order_history_can_read_the_documented_example()
    {
        var example = JsonSerializer.SerializeToUtf8Bytes(Example(OrderHistory.OrderChanged.EventType));

        OrderHistory.OrderChanged.TryRead(example, out var changed, out var problem).ShouldBeTrue(problem);
        AllFilled(changed!);
    }

    private static JsonNode Example(string type) =>
        Messages.Select(m => m.Value!).SingleOrDefault(m => (string?)m["name"] == type).ShouldNotBeNull($"{type} is not in {ContractFile.Current}")
            ["examples"]![0]!["payload"]!;

    private static void AllFilled(object value)
    {
        foreach (var property in value.GetType().GetProperties())
        {
            var read = property.GetValue(value);
            // A number that is not found becomes 0, not null.
            (read is null or 0 or 0m).ShouldBeFalse($"{value.GetType().FullName}.{property.Name} is not in the example: renamed?");
        }
    }
}
