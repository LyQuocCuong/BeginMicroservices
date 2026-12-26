using PactNet.Verifier;

namespace ShopFlow.Lab18.Tests;

/// <summary>On a laptop the contracts come from the folder. The pipeline sets PACT_BROKER, and then they come from the broker.</summary>
public static class BrokerRules
{
    public static IPactVerifierSource From(this IPactVerifier verifier, string file) =>
        Environment.GetEnvironmentVariable("PACT_BROKER") is { Length: > 0 } broker
            ? verifier.FromBroker(new Uri(broker), Environment.GetEnvironmentVariable("PACT_VERSION")!, Environment.GetEnvironmentVariable("PACT_BRANCH")!)
            : verifier.WithFileSource(new FileInfo(Path.Combine(Pacts.Folder, file)));

    public static IPactVerifierSource FromBroker(this IPactVerifier verifier, Uri broker, string version, string branch) =>
        verifier.WithPactBrokerSource(broker, options => options
            // Which contracts count: of every version that runs somewhere, and of what consumers will bring next.
            .ConsumerVersionSelectors(new ConsumerVersionSelector { DeployedOrReleased = true }, new ConsumerVersionSelector { MainBranch = true })
            // A contract that this provider never fulfilled is a wish, not a promise. It is reported, but it does not stop our build.
            .EnablePending()
            .ProviderBranch(branch)
            .PublishResults(version, results => results.ProviderBranch(branch)));
}
