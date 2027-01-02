using ShopFlow.Recovery;

namespace ShopFlow.Lab33.Tests;

public sealed class BooksTests
{
    private static readonly DateTimeOffset Noon = new(2027, 1, 2, 12, 0, 0, TimeSpan.Zero);
    private static Line Order(int n, int quantity = 1) => new(new Guid(n, 0, 0, new byte[8]), "p1", quantity, quantity * 10m, Noon.AddSeconds(n));
    private static Line Reservation(int n, int quantity = 1) => Order(n, quantity) with { Amount = null };
    private static Line Charge(int n, int quantity = 1) => Order(n, quantity) with { Product = null, Quantity = null };
    private static Finding[] Compare(Line[] orders, Line[] reservations, Line[] charges) => [.. Books.Compare(orders, reservations, charges).Select(d => d.Finding)];

    [Fact] public void Three_books_that_agree() => Compare([Order(1), Order(2)], [Reservation(2), Reservation(1)], [Charge(1), Charge(2)]).ShouldBeEmpty();
    [Fact] public void Inventory_has_been_restored_and_has_not_caught_up() => Compare([Order(1), Order(2)], [Reservation(1)], [Charge(1), Charge(2)]).ShouldBe([Finding.NotReserved]);
    [Fact] public void Nobody_has_paid() => Compare([Order(1)], [Reservation(1)], []).ShouldBe([Finding.NotCharged]);
    [Fact] public void Ordering_has_been_restored_and_has_forgotten_a_customer() => Compare([], [Reservation(1)], [Charge(1)]).ShouldBe([Finding.ReservedForNobody, Finding.ChargedForNobody], ignoreOrder: true);
    [Fact] public void Another_quantity() => Compare([Order(1, 3)], [Reservation(1, 2)], [Charge(1, 3)]).ShouldBe([Finding.OtherQuantity]);
    [Fact] public void Another_amount() => Compare([Order(1, 3)], [Reservation(1, 3)], [Charge(1, 2)]).ShouldBe([Finding.OtherAmount]);

    private static Difference[] Differences(Finding finding, int count) => [.. Enumerable.Range(1, count).Select(n => new Difference(finding, Order(n)))];

    [Fact]
    public void A_machine_reserves_and_people_decide_about_money()
    {
        var plan = Plan.For([.. Differences(Finding.NotReserved, 3), .. Differences(Finding.ChargedForNobody, 2), .. Differences(Finding.OtherAmount, 1)], max: 100);
        (plan.Reserve.Count, plan.ForPeople, plan.Refused).ShouldBe((3, 3, null));
    }

    [Fact]
    public void A_repair_that_is_too_big_is_probably_a_misunderstanding() => Plan.For(Differences(Finding.NotReserved, 101), max: 100).Refused.ShouldNotBeNull();
}
