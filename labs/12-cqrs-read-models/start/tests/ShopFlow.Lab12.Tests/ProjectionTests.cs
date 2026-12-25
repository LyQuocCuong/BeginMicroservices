using System.Security.Cryptography;
using System.Text.Json;
using ShopFlow.ReadModels;

namespace ShopFlow.Lab12.Tests;

/// <summary>TODO 1. No database: a projection is a pure function.</summary>
public class ProjectionTests
{
    private static readonly PersonalData Person = SampleOrders.Customer(1).Person;
    private static readonly OrderEvent[] Life = [.. Some.Order("SO-1").ToEvents(SampleOrders.Customer(1), RandomNumberGenerator.GetBytes(32))];
    private static OrderEvent Placed => Life[0];
    private static OrderEvent Paid => Life[1];
    private static OrderEvent Shipped => Life[2];

    private static OrderView Fold(params OrderEvent[] events) => events.Aggregate((OrderView?)null, (v, e) => OrderProjection.Apply(v, e, Person))!;

    [Fact]
    public void Events_in_order_fill_the_document()
    {
        var view = Fold(Placed, Paid, Shipped);

        view.Status.ShouldBe(OrderStatus.Shipped);
        view.Version.ShouldBe(3);
        view.CustomerName.ShouldBe("Nguyễn Thị Ánh");
        view.Amount.ShouldBe(110_000m);
        view.PaymentMethod.ShouldBe("card");
        view.Carrier.ShouldBe("GHN");
    }

    [Fact]
    public void Break_1_when_the_last_arrival_wins_a_shipped_order_becomes_paid_again()
    {
        var view = new[] { Placed, Shipped, Paid }.Aggregate((OrderView?)null, (v, e) => OrderProjection.ApplyAsItComes(v, e, Person))!;

        view.Status.ShouldBe(OrderStatus.Paid);         // the customer has the parcel in the hand and reads "paid"
        view.TrackingCode.ShouldNotBeNull();
    }

    [Fact]
    public void OrderShipped_before_OrderPaid_never_moves_the_status_backwards()
    {
        var early = Fold(Placed, Shipped);
        early.Status.ShouldBe(OrderStatus.Placed);
        early.Version.ShouldBe(1);
        early.Pending.Select(p => p.Sequence).ShouldBe([3]);

        var complete = Fold(Placed, Shipped, Paid);
        complete.Status.ShouldBe(OrderStatus.Shipped);
        complete.PaymentMethod.ShouldBe("card");        // "the highest version wins" alone would lose this
        complete.Pending.ShouldBeEmpty();
    }

    [Fact]
    public void Every_order_of_arrival_gives_the_same_document()
    {
        var expected = JsonSerializer.Serialize(Fold(Placed, Paid, Shipped));
        OrderEvent[][] arrivals =
        [
            [Placed, Shipped, Paid], [Paid, Placed, Shipped], [Paid, Shipped, Placed], [Shipped, Placed, Paid], [Shipped, Paid, Placed],
            [Placed, Placed, Shipped, Paid, Shipped, Paid], [Shipped, Shipped, Paid, Paid, Placed, Placed],
        ];
        foreach (var arrival in arrivals) JsonSerializer.Serialize(Fold(arrival)).ShouldBe(expected);
    }

    [Fact]
    public void A_repeated_event_changes_nothing_at_all()
    {
        var view = Fold(Placed, Paid);
        OrderProjection.Apply(view, Placed, Person).ShouldBeSameAs(view);
        OrderProjection.Apply(view, Paid, Person).ShouldBeSameAs(view);

        var waiting = Fold(Placed, Shipped);
        OrderProjection.Apply(waiting, Shipped, Person).ShouldBeSameAs(waiting);
    }
}

public class PersonalDataTests
{
    private static readonly PersonalData Person = SampleOrders.Customer(1).Person;

    [Fact]
    public void The_event_on_the_wire_does_not_contain_the_name_or_the_phone()
    {
        var key = RandomNumberGenerator.GetBytes(32);
        var placed = Some.Order("SO-1").ToEvents(SampleOrders.Customer(1), key).First();
        var json = System.Text.Encoding.UTF8.GetString(placed.ToBytes());

        json.ShouldNotContain(Person.Phone);
        json.ShouldNotContain("Lê Lợi");
        PersonalDataVault.Open(key, "C-00001", OrderEvent.FromBytes(placed.ToBytes()).Person).ShouldBe(Person);
    }

    [Fact]
    public void Without_the_right_key_the_person_is_gone()
    {
        var bytes = PersonalDataVault.Seal(RandomNumberGenerator.GetBytes(32), "C-00001", Person);

        PersonalDataVault.Open(null, "C-00001", bytes).ShouldBe(PersonalData.Erased);
        PersonalDataVault.Open(RandomNumberGenerator.GetBytes(32), "C-00001", bytes).ShouldBe(PersonalData.Erased);     // came back with a new key
    }

    [Theory]
    [InlineData("0900001234", "0900001234")]
    [InlineData("+84 900 001 234", "0900001234")]
    [InlineData("0084900001234", "0900001234")]
    [InlineData("0900-001.234", "0900001234")]
    [InlineData("1234", "1234")]
    [InlineData("nguyen", null)]
    [InlineData("12", null)]
    public void Phone_numbers_have_one_form(string typed, string? expected) => PhoneNumber.Normalize(typed).ShouldBe(expected);
}
