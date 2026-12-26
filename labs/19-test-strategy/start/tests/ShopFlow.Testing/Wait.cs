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
        // TODO Lab 19 (1): ask, and return the first answer that is good. If it is not, ask again after a very short pause.
        //   The limit is only for giving up (limit ?? Limit). Then throw WaitTimeoutException: what was wanted, and the last answer.
        //   An HttpRequestException means "not up yet", so go on. Any other exception is a mistake in the test: let it out.
        await Task.CompletedTask;
        throw new NotImplementedException("TODO Lab 19 (1)");
    }
}
