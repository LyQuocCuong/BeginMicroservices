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
            // The real mapping and the real JSON settings. An object written by hand here would only prove that the test is right.
            .WithMessages(messages => messages.Add("an order was placed", () => OrderEvents.Placed(Example)), events.Json)
            .From("Notification-Ordering.json")
            .Verify();
    }

    private static readonly Order Example = new(Guid.CreateVersion7(), "minh", "CUP-07", 30, 2, 1_980_000, DateTimeOffset.UtcNow);
}
