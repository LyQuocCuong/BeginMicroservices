using Microsoft.Extensions.DependencyInjection;
using ShopFlow.Tests;

namespace ShopFlow.Platform.Tests;

/// <summary>Every service of the system, without Docker. A new service gets ONE line here, and the whole standard is checked for it.</summary>
public static class ServiceHosts
{
    public static TheoryData<string> All => ["catalog", "inventory", "ordering", "payment", "notification", "fulfilment", "order-history", "web-bff", "gateway"];
    public static TheoryData<string> WithDatabase => ["catalog", "inventory", "ordering", "payment", "notification", "order-history"];
    public static TheoryData<string> WithoutDatabase => ["web-bff", "gateway"];

    public static ServiceHost Start(string service, Action<IServiceCollection>? services = null) => service switch
    {
        "catalog" => ServiceHost.For<Catalog.ProductStore>(services),
        "inventory" => ServiceHost.For<Inventory.StockStore>(services),
        "ordering" => ServiceHost.For<Ordering.OrderStore>(services),
        "payment" => ServiceHost.For<Payment.PaymentStore>(services),
        "notification" => ServiceHost.For<Notification.NotificationStore>(services),
        "fulfilment" => ServiceHost.For<Fulfilment.FulfilmentDesk>(services),
        "order-history" => ServiceHost.For<OrderHistory.OrderFeed>(services, ("ConnectionStrings:database", "mongodb://127.0.0.1:1/order-history")),
        "web-bff" => ServiceHost.For<Web.Bff.OrderPageComposer>(services),
        "gateway" => ServiceHost.For<Gateway.ClientDirectory>(services, ("services:catalog:http:0", "http://127.0.0.1:1")),
        _ => throw new ArgumentOutOfRangeException(nameof(service), service, null),
    };
}
