using Npgsql;
using StackExchange.Redis;

namespace ShopFlow.FlashSale.Handover;

/// <summary>Runs in every replica. Redis or PostgreSQL may be away for a while: the messages wait.</summary>
public sealed class HandoverWorker(OrderHandover handover, SaleSettings settings, ILogger<HandoverWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var nextLook = 0L;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var moved = await handover.MoveNewAsync(stoppingToken);
                if (Environment.TickCount64 >= nextLook)
                {
                    moved += await handover.MoveAbandonedAsync(settings.ReclaimAfter, stoppingToken);
                    nextLook = Environment.TickCount64 + 1000;
                }
                if (moved == 0) await Task.Delay(20, stoppingToken);
            }
            catch (RedisServerException ex) when (ex.Message.StartsWith("NOGROUP", StringComparison.Ordinal)) { await handover.EnsureGroupAsync(); }
            catch (Exception ex) when (ex is RedisException or RedisTimeoutException or NpgsqlException or TimeoutException)
            {
                logger.LogWarning("Handover waits: {Problem}", ex.Message);
                await Task.Delay(500, stoppingToken);
            }
        }
    }
}
