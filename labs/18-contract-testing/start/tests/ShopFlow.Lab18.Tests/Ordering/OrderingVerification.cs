using PactNet.Verifier;
using ShopFlow.Ordering;

namespace ShopFlow.Lab18.Tests.Ordering;

/// <summary>Does the event of Ordering contain what its consumers rely on? Lives in the repository of Ordering.</summary>
public sealed class OrderingVerification
{
    [Fact]
    public void T4_Ordering_keeps_the_contract_with_Notification() => Verify();

    internal static void Verify(string? change = null)
    {
        var events = new OrderEvents(change ?? Environment.GetEnvironmentVariable("Ordering__Change"));
        using var verifier = new PactVerifier("Ordering", Pacts.Reading());
        verifier
            // TODO Lab 18 (4): this message was typed by hand, so it is always right, whatever Ordering really sends.
            //   Use the mapping and the JSON settings that production uses (OrderEvents), with Example.
            .WithMessages(messages => messages.Add("an order was placed", () => new { orderId = Guid.CreateVersion7(), customerId = "lan", total = 385_000, currency = "VND" }))
            .From("Notification-Ordering.json")
            .Verify();
    }

    private static readonly Order Example = new(Guid.CreateVersion7(), "minh", "CUP-07", 30, 2, 1_980_000, DateTimeOffset.UtcNow);
}
