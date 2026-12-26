using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using ShopFlow.Messaging;
using ShopFlow.Payment;
using ShopFlow.Testing;

namespace ShopFlow.Payment.Tests;

/// <summary>The whole of Payment with a real broker; only the bank is a fake.</summary>
public sealed class CashierTests : IAsyncLifetime
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly Infrastructure infrastructure = new();
    private WebApplicationFactory<PaymentApp> payment = null!;
    private Bus bus = null!;

    private sealed class FakeBank : IBank
    {
        public Task<bool> ChargeAsync(string customer, decimal amount, CancellationToken ct) => Task.FromResult(customer != "C-POOR");
    }

    public async ValueTask InitializeAsync()
    {
        var (broker, prefix) = (await infrastructure.BrokerAsync(), Infrastructure.NewPrefix());
        bus = new Bus(broker, prefix);
        payment = new WebApplicationFactory<PaymentApp>().WithWebHostBuilder(host => host
            .UseSetting("ConnectionStrings:rabbitmq", broker).UseSetting("Messaging:Prefix", prefix)
            .ConfigureTestServices(services => services.AddSingleton<IBank, FakeBank>()));
        payment.CreateClient();   // starts it
    }

    [Fact]
    public async Task Money_that_arrives_is_announced_and_a_refusal_is_not()
    {
        await using var ear = await Ear<PaymentReceived>.OnAsync(bus, "payment-received");
        var (refused, paid) = (Guid.NewGuid(), Guid.NewGuid());
        await bus.SendAsync("order-placed", new OrderPlaced(refused, "C-POOR", 10), Ct);
        await bus.SendAsync("order-placed", new OrderPlaced(paid, "C-1042", 20), Ct);

        // Nobody can wait for something that does not come. But Payment works in order: once the second one is here,
        // the first one has been dealt with too.
        (await ear.HearsAsync(p => p.OrderId == paid, Ct)).Amount.ShouldBe(20);
        ear.Heard.ShouldNotContain(p => p.OrderId == refused);
    }

    public async ValueTask DisposeAsync()
    {
        await payment.DisposeAsync();
        await bus.DisposeAsync();
        await infrastructure.DisposeAsync();
    }
}
