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
            // TODO Lab 18 (6): only the newest contract of every consumer is checked, and every contract can stop our build.
            //   1. Check also what runs in an environment now: DeployedOrReleased.
            //   2. A contract that we never fulfilled must not stop our build: pending pacts.
            .ConsumerVersionSelectors(new ConsumerVersionSelector { MainBranch = true })
            .ProviderBranch(branch)
            .PublishResults(version, results => results.ProviderBranch(branch)));
}
