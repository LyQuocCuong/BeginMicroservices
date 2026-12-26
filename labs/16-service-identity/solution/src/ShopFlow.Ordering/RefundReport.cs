namespace ShopFlow.Ordering;

/// <summary>Work of our own: count what was refunded. No user has asked for it, and there is no user in the token.</summary>
public sealed class RefundReport(PaymentClient payment)
{
    public async Task<decimal> TotalRefundedAsync(CancellationToken ct) =>
        (await payment.AllAsync(ct)).Where(p => p.RefundedBy is not null).Sum(p => p.Amount);
}

/// <summary>At night in real life, every 30 seconds in the lab.</summary>
public sealed class RefundReportJob(IServiceScopeFactory scopes, ILogger<RefundReportJob> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                await using var scope = scopes.CreateAsyncScope();
                try { log.LogInformation("Refunded so far: {Total}", await scope.ServiceProvider.GetRequiredService<RefundReport>().TotalRefundedAsync(stoppingToken)); }
                catch (Exception e) when (!stoppingToken.IsCancellationRequested) { log.LogWarning("No report this time: {Reason}", e.Message); }
            }
        }
        catch (OperationCanceledException) { }
    }
}
