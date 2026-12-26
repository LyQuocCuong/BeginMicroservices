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
        // Compare with what runs in production now, not with the latest version of everybody.
        var answer = await pact("can-i-deploy", "--pacticipant", service, "--version", version, "--to-environment", Production);
        if (answer.ExitCode != 0) return (false, answer.Output);

        await deploy();

        // Only after a deployment that worked: from here on, everybody else is checked against this version.
        var recorded = await pact("record-deployment", "--pacticipant", service, "--version", version, "--environment", Production);
        if (recorded.ExitCode != 0) throw new InvalidOperationException($"{service} {version} runs in production but the broker does not know: {recorded.Output}");
        return (true, answer.Output);
    }

    /// <summary>A consumer hands in its contracts. The version is the commit, the branch tells the broker which contract is the main one.</summary>
    public async Task PublishAsync(string version, string branch, params string[] files)
    {
        var published = await pact(["publish", .. files, "--consumer-app-version", version, "--branch", branch]);
        if (published.ExitCode != 0) throw new InvalidOperationException(published.Output);
    }
}
