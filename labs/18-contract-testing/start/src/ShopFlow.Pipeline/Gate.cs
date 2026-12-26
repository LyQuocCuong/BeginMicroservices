namespace ShopFlow.Pipeline;

public sealed record CliResult(int ExitCode, string Output);

/// <summary>Runs "pact broker ..." with these arguments. The pipeline uses the container sf18-cli, a test uses its own.</summary>
public delegate Task<CliResult> PactCli(params string[] arguments);

/// <summary>The last steps of every pipeline: may this version go to production, and if it went, tell the broker.</summary>
public sealed class Gate(PactCli pact)
{
    public const string Production = "production";

    /// <param name="deploy">The deployment itself. Throws when it fails.</param>
    /// <returns>Whether the version was deployed, and what the broker said.</returns>
    public async Task<(bool Deployed, string Answer)> DeployAsync(string service, string version, Func<Task> deploy)
    {
        // TODO Lab 18 (5): three steps, in this order:
        //   1. pact("can-i-deploy", ...) for this service and version, against what runs in production now. Exit code not 0: return (false, answer).
        //   2. await deploy()
        //   3. pact("record-deployment", ...). Not when the deployment failed. What if this step itself fails?
        await deploy();
        return (true, "nobody was asked");
    }

    /// <summary>A consumer hands in its contracts. The version is the commit, the branch tells the broker which contract is the main one.</summary>
    public async Task PublishAsync(string version, string branch, params string[] files)
    {
        var published = await pact(["publish", .. files, "--consumer-app-version", version, "--branch", branch]);
        if (published.ExitCode != 0) throw new InvalidOperationException(published.Output);
    }
}
