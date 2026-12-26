using ShopFlow.Pipeline;

namespace ShopFlow.Lab18.Tests.Pipeline;

public sealed class GateTests
{
    private readonly List<string> log = [];

    [Fact]
    public async Task T5_First_the_question_then_the_deployment_then_the_note()
    {
        (await new Gate(Cli(says: 0)).DeployAsync("Catalog", "abc123", Deploy)).Deployed.ShouldBeTrue();
        log.ShouldBe([
            "can-i-deploy --pacticipant Catalog --version abc123 --to-environment production",
            "the deployment",
            "record-deployment --pacticipant Catalog --version abc123 --environment production"]);
    }

    [Fact]
    public async Task T5_When_the_broker_says_no_nothing_is_deployed()
    {
        var (deployed, answer) = await new Gate(Cli(says: 1)).DeployAsync("Catalog", "abc123", Deploy);
        deployed.ShouldBeFalse();
        answer.ShouldBe("answer");
        log.Count.ShouldBe(1);
    }

    [Fact]
    public async Task T5_A_deployment_that_failed_is_not_noted_down()
    {
        await Should.ThrowAsync<IOException>(() => new Gate(Cli(says: 0)).DeployAsync("Catalog", "abc123", () => throw new IOException("no space")));
        log.Count.ShouldBe(1);
    }

    private PactCli Cli(int says) => arguments => { log.Add(string.Join(' ', arguments)); return Task.FromResult(new CliResult(says, "answer")); };
    private Task Deploy() { log.Add("the deployment"); return Task.CompletedTask; }
}
