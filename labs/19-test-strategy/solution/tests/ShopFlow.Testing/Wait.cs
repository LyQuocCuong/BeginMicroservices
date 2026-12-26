using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace ShopFlow.Testing;

/// <summary>Not a failed assertion: the thing we waited for never came. The message says what we saw last.</summary>
public sealed class WaitTimeoutException(string message, Exception? last) : TimeoutException(message, last);

public static class Wait
{
    /// <summary>One place for the limit. It is long, because only a failing test ever waits that long.</summary>
    public static TimeSpan Limit { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>Asks again and again, and returns the first answer that is good.</summary>
    public static async Task<T> UntilAsync<T>(Func<Task<T>> ask, Func<T, bool> good, CancellationToken ct = default, TimeSpan? limit = null,
        [CallerArgumentExpression(nameof(good))] string wanted = "")
    {
        var (waited, max) = (Stopwatch.StartNew(), limit ?? Limit);
        object? last = "nothing";
        Exception? error = null;
        while (true)
        {
            try
            {
                var answer = await ask();
                if (good(answer)) return answer;
                (last, error) = (answer, null);
            }
            catch (HttpRequestException ex) { (last, error) = (ex.Message, ex); }   // the service may not be up yet
            if (waited.Elapsed >= max) throw new WaitTimeoutException($"Waited {max.TotalSeconds:0.#} s for {wanted}. The last answer was: {last}", error);
            await Task.Delay(25, ct);
        }
    }
}
