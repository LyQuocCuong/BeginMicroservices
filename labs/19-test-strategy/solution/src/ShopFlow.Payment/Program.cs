using ShopFlow.Messaging;
using ShopFlow.Payment;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddBus(builder.Configuration).AddSingleton<IBank, SlowBank>().AddHostedService<Cashier>();
var app = builder.Build();
app.MapGet("/health", () => "ok");
app.Run();

namespace ShopFlow.Payment
{
    public sealed record OrderPlaced(Guid OrderId, string CustomerId, decimal Total);
    public sealed record PaymentReceived(Guid OrderId, decimal Amount);

    public interface IBank { Task<bool> ChargeAsync(string customer, decimal amount, CancellationToken ct); }

    /// <summary>Stands for a bank: it needs a moment, sometimes a long one, and refuses more than 10 million.</summary>
    public sealed class SlowBank : IBank
    {
        public async Task<bool> ChargeAsync(string customer, decimal amount, CancellationToken ct)
        {
            await Task.Delay(Random.Shared.Next(100, 900), ct);
            return amount <= 10_000_000;
        }
    }

    public sealed class Cashier(Bus bus, IBank bank, ILogger<Cashier> log) : Listener<OrderPlaced>(bus, "order-placed", log)
    {
        private readonly Bus bus = bus;

        protected override async Task HandleAsync(OrderPlaced order, CancellationToken ct)
        {
            if (await bank.ChargeAsync(order.CustomerId, order.Total, ct))
                await bus.SendAsync("payment-received", new PaymentReceived(order.OrderId, order.Total), ct);
        }
    }

    public sealed class PaymentApp;
}
