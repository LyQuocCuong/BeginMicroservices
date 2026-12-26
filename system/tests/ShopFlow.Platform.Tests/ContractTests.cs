using System.Reflection;
using System.Text.Json;
using ShopFlow.Messaging;
using Wolverine.Attributes;
using YamlDotNet.RepresentationModel;

namespace ShopFlow.Platform.Tests;

/// <summary>Every service has its own copy of the events. This is what keeps the copies honest.</summary>
public sealed class ContractTests
{
    private static readonly YamlMappingNode Messages = Load();

    public static TheoryData<Type> Copies => [.. new[] { typeof(Ordering.OrderStore), typeof(Payment.PaymentStore), typeof(Inventory.StockStore), typeof(Notification.NotificationStore) }
        .SelectMany(marker => marker.Assembly.GetExportedTypes())
        .Where(type => type.GetCustomAttribute<MessageIdentityAttribute>() is not null)];

    [Fact]
    public void Four_services_declare_eight_copies() => Copies.Count.ShouldBe(8);

    /// <summary>The type exists in the document, and every property of the copy is filled from the documented example.</summary>
    [Theory, MemberData(nameof(Copies))]
    public void A_copy_can_read_the_documented_example(Type copy)
    {
        var name = copy.GetCustomAttribute<MessageIdentityAttribute>()!.Alias;
        var message = Messages.Children.Values.Cast<YamlMappingNode>().SingleOrDefault(m => (string?)m["name"] == name);
        message.ShouldNotBeNull($"{name} is not in shopflow.asyncapi.yaml");

        var value = ToJson(message["examples"][0]["payload"]["data"]).Deserialize(copy, ServiceMessaging.Json).ShouldNotBeNull();
        foreach (var property in copy.GetProperties())
            property.GetValue(value).ShouldNotBeNull($"{copy.FullName}.{property.Name} is not in the example: renamed?");
    }

    private static YamlMappingNode Load()
    {
        var yaml = new YamlStream();
        using var reader = File.OpenText(Path.Combine(AppContext.BaseDirectory, "shopflow.asyncapi.yaml"));
        yaml.Load(reader);
        return (YamlMappingNode)yaml.Documents[0].RootNode["components"]["messages"];
    }

    private static JsonElement ToJson(YamlNode node) => JsonSerializer.SerializeToElement(Plain(node));

    private static object? Plain(YamlNode node) => node switch
    {
        YamlMappingNode map => map.Children.ToDictionary(c => ((YamlScalarNode)c.Key).Value!, c => Plain(c.Value)),
        YamlSequenceNode list => list.Children.Select(Plain).ToList(),
        YamlScalarNode { Value: "true" or "false" } flag => flag.Value == "true",
        YamlScalarNode { Style: YamlDotNet.Core.ScalarStyle.Plain } plain when decimal.TryParse(plain.Value, out var number) => number,
        YamlScalarNode text => text.Value,
        _ => throw new NotSupportedException(node.GetType().Name),
    };
}
