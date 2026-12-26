using System.Diagnostics;
using ShopFlow.FlashSale.Desks;

namespace ShopFlow.FlashSale;

/// <summary>Break and Fix on purpose instead of by luck: the first request that reaches the configured step kills or stops its process.</summary>
public sealed class Trouble(SaleSettings settings) : ITrouble
{
    private int _done;

    public async Task AtAsync(string step)
    {
        if (step != settings.KillAt && step != settings.PauseAt) return;
        if (Interlocked.Exchange(ref _done, 1) != 0) return;
        if (step == settings.KillAt) Process.GetCurrentProcess().Kill();   // no finally, no Dispose, no goodbye
        await Task.Delay(settings.PauseFor);
    }
}
