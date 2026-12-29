using OpenFeature;
using OpenFeature.Model;
using OpenFeature.Providers.Flagd;

namespace ShopFlow.Checkout;

public sealed class Flags(IFeatureClient client)
{
    /// <summary>
    /// The second argument is the answer when nobody can be asked: flagd is down, the flag was deleted, somebody misspelled it.
    /// So it has to be the behaviour that worked yesterday.
    /// </summary>
    public Task<bool> UseNewCardCheckAsync(string customer, CancellationToken ct) =>
        client.GetBooleanValueAsync("new-card-check", false, EvaluationContext.Builder().SetTargetingKey(customer).Build(), cancellationToken: ct);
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
