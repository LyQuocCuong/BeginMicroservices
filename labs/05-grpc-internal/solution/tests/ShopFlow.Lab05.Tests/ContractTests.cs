using Google.Protobuf;
using ShopFlow.Contracts.Catalog.V1;
using ShopFlow.Lab05.Tests.History;

namespace ShopFlow.Lab05.Tests;

/// <summary>No server needed: a contract change is safe or not depending on what the bytes mean to the other side.</summary>
public sealed class ContractTests
{
    private static readonly PriceOld Old = new() { Sku = "SKU-000001", Price = 12.5, Currency = "USD" };
    private static readonly PriceExpanded Expanded = new() { Sku = "SKU-000001", Price = 12.5, Currency = "USD", PriceCents = 1250 };
    private static readonly Price Current = new() { Sku = "SKU-000001", Currency = "USD", PriceCents = 1250 };

    [Fact]
    public void While_both_fields_are_sent_old_and_new_clients_read_the_right_price()
    {
        PriceOld.Parser.ParseFrom(Expanded.ToByteArray()).Price.ShouldBe(12.5);
        Price.Parser.ParseFrom(Expanded.ToByteArray()).PriceCents.ShouldBe(1250);
    }

    [Fact]
    public void An_old_client_keeps_fields_it_does_not_know()
    {
        var passedOn = PriceOld.Parser.ParseFrom(Expanded.ToByteArray()).ToByteArray();   // e.g. a proxy built last year

        PriceExpanded.Parser.ParseFrom(passedOn).PriceCents.ShouldBe(1250);
    }

    [Fact]
    public void After_the_field_is_removed_an_old_client_reads_a_price_of_zero()
    {
        // No exception. That is why the old field may only go when no old client is left.
        PriceOld.Parser.ParseFrom(Current.ToByteArray()).Price.ShouldBe(0);
    }

    [Fact]
    public void A_new_client_can_tell_a_missing_price_from_a_free_product()
    {
        Price.Parser.ParseFrom(Old.ToByteArray()).HasPriceCents.ShouldBeFalse();
        Price.Parser.ParseFrom(new Price { PriceCents = 0 }.ToByteArray()).HasPriceCents.ShouldBeTrue();
    }

    [Fact]
    public void Reusing_a_field_number_gives_wrong_prices_without_an_error()
    {
        PriceNumberReused.Parser.ParseFrom(Old.ToByteArray()).PriceCents.ShouldBe(0);
        PriceNumberReusedSameWireType.Parser.ParseFrom(Old.ToByteArray()).PriceCents.ShouldBe(4_623_226_492_472_524_800UL);
    }

    [Fact]
    public void The_number_and_the_name_of_the_removed_field_are_reserved()
    {
        var contract = Price.Descriptor.ToProto();

        contract.ReservedRange.ShouldContain(r => r.Start <= 2 && 2 < r.End);
        contract.ReservedName.ShouldContain("price");
    }
}
