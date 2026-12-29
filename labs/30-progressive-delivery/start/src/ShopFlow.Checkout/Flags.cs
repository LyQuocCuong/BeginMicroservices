using OpenFeature;
using OpenFeature.Providers.Flagd;

namespace ShopFlow.Checkout;

public sealed class Flags
{
    /// <summary>
    /// TODO Lab 30 (5): Ask the flag "new-card-check" for this customer. The targeting key of the EvaluationContext is the customer.
    /// What is the right answer when nobody can be asked, because flagd is down or the flag was deleted?
    /// </summary>
    public Task<bool> UseNewCardCheckAsync(string customer, CancellationToken ct) => Task.FromResult(false);
}

/// <summary>
/// Connects to flagd in the background. A shop that cannot start because the flags are missing would be worse than a shop without flags.
/// </summary>
public sealed class ConnectToFlagd(IConfiguration configuration, ILogger<ConnectToFlagd> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        if (configuration["Flagd:Host"] is not { Length: > 0 } host) return;
        // IN_PROCESS: flagd sends the rules once, and every change of them. We answer the question ourselves, without a call per checkout,
        // and we still know the last rules when flagd is gone.
        var provider = new FlagdProvider(FlagdConfig.Builder().WithHost(host).WithPort(configuration.GetValue("Flagd:Port", 8015))
            .WithResolverType(ResolverType.IN_PROCESS).Build());
        try { await Api.Instance.SetProviderAsync(provider, ct); }
        catch (Exception problem) when (!ct.IsCancellationRequested) { log.LogWarning(problem, "No flags yet. Everybody gets the defaults."); }
    }
}
