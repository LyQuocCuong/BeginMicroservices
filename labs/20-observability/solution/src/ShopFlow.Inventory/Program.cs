using System.Collections.Concurrent;
using Grpc.Core;
using ShopFlow.Contracts.Inventory.V1;
using ShopFlow.Telemetry;

var builder = WebApplication.CreateBuilder(args);
builder.AddTelemetry("inventory");
builder.Services.AddGrpc();
builder.Services.AddSingleton<Shelves>();

var app = builder.Build();
app.MapGrpcService<StockService>();
app.Run();

/// <summary>In memory, because stock is not what this lab is about.</summary>
public sealed class Shelves(IConfiguration configuration)
{
    private readonly ConcurrentDictionary<string, int> _left = [];
    private readonly int _each = configuration.GetValue("Stock:Each", 1000);

    public int Take(string sku, int quantity) => _left.AddOrUpdate(sku, _each - quantity, (_, left) => left - quantity);
    public void PutBack(string sku, int quantity) => _left.AddOrUpdate(sku, _each, (_, left) => left + quantity);
}

public sealed class StockService(Shelves shelves, ILogger<StockService> log) : Stock.StockBase
{
    public override Task<ReserveReply> Reserve(ReserveRequest request, ServerCallContext context)
    {
        using var _ = log.BeginOrder(request.OrderId);
        var left = shelves.Take(request.Sku, request.Quantity);
        if (left < 0)
        {
            shelves.PutBack(request.Sku, request.Quantity);
            return Task.FromResult(new ReserveReply { Reserved = false });
        }
        log.LogInformation("Reserved {Quantity} x {Sku}, {Left} left", request.Quantity, request.Sku, left);
        return Task.FromResult(new ReserveReply { Reserved = true });
    }
}

public sealed class InventoryApp;
