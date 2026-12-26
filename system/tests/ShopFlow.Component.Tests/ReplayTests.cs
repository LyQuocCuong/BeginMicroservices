using ShopFlow.Fulfilment;
using Temporalio.Common;
using Temporalio.Worker;

namespace ShopFlow.Component.Tests;

/// <summary>
/// Orders wait for days, so every release meets orders that were started by an older one. These histories were recorded with the first
/// release. When this test fails, the change would leave waiting orders stuck: use Workflow.Patched() (Lab 15), do not record again.
/// </summary>
public sealed class ReplayTests
{
    [Theory, InlineData("approved.json"), InlineData("nobody-answered.json")]
    public async Task This_release_can_continue_the_orders_of_the_older_ones(string file)
    {
        var history = WorkflowHistory.FromJson(file, await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Histories", file), TestContext.Current.CancellationToken));

        await new WorkflowReplayer(new WorkflowReplayerOptions().AddWorkflow<FulfilmentWorkflow>())
            .ReplayWorkflowAsync(history, cancellationToken: TestContext.Current.CancellationToken);   // throws when the decisions differ
    }
}
