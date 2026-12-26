using PactNet.Exceptions;

namespace ShopFlow.Lab18.Tests.Ordering;

/// <summary>A test of the contract about the event: strict enough for Notification, loose enough for Ordering.</summary>
public sealed class EventQualityTests
{
    [Theory, InlineData("drop-total"), InlineData("drop-orderId"), InlineData("drop-currency")]
    public void T4_A_change_that_breaks_Notification_is_found(string change) => Should.Throw<PactVerificationFailedException>(() => OrderingVerification.Verify(change));

    [Theory, InlineData("drop-sku"), InlineData("drop-quantity"), InlineData("drop-placedAt")]
    public void T4_A_change_that_Notification_does_not_notice_is_allowed(string change) => OrderingVerification.Verify(change);
}
