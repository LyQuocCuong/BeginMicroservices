namespace ShopFlow.Ordering;

/// <summary>For the lab only: what goes wrong at the moment.</summary>
public sealed class Faults
{
    public sealed record Setting(double FailPercent = 0, int DelayMilliseconds = 0, bool HoldAnswers = false);

    public Setting Now { get; set; } = new();

    public async Task HurtAsync(CancellationToken ct)
    {
        if (Now.DelayMilliseconds > 0) await Task.Delay(Now.DelayMilliseconds, ct);
        if (Random.Shared.NextDouble() * 100 < Now.FailPercent) throw new InvalidOperationException("The payment page of the bank does not answer");
    }
}

public sealed class Workers(OrderBook book, ConfirmationJudge judge, Faults faults, ILogger<Workers> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stopping)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        while (await timer.WaitForNextTickAsync(stopping))
            try
            {
                if (!faults.Now.HoldAnswers) await book.AnswerWaitingAsync(stopping);
                await judge.JudgeAsync(stopping);
            }
            catch (Exception e) when (e is not OperationCanceledException) { log.LogError(e, "Will try again in a second"); }
    }
}
