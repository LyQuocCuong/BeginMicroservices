namespace ShopFlow.Tests;

public static class Eventually
{
    /// <summary>Waits for a condition, not for a time: returns as soon as the assertion holds.</summary>
    public static async Task HoldsAsync(Func<Task> assertion, CancellationToken ct, int seconds = 60)
    {
        var giveUp = DateTime.UtcNow.AddSeconds(seconds);
        while (true)
        {
            try { await assertion(); return; }
            catch (Exception ex) when (ex is ShouldAssertException or HttpRequestException && DateTime.UtcNow < giveUp) { await Task.Delay(100, ct); }
        }
    }
}
