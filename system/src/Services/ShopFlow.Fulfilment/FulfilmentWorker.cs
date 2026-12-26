using Temporalio.Client;
using Temporalio.Extensions.Hosting;
using Temporalio.Worker;

namespace ShopFlow.Fulfilment;

/// <summary>
/// Runs the workflows. AddHostedTemporalWorker does the same, but it ends the whole process when Temporal is away at the start. The
/// ShopFlow standard says: a service whose dependency is late starts, stays alive and tries again.
/// </summary>
public sealed class FulfilmentWorker(ITemporalClient temporal, IServiceProvider services, ILoggerFactory logs) : BackgroundService
{
    private readonly ILogger _log = logs.CreateLogger<FulfilmentWorker>();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await temporal.Connection.ConnectAsync().WaitAsync(stoppingToken);
                var options = new TemporalWorkerOptions(FulfilmentWorkflow.TaskQueue)
                {
                    LoggerFactory = logs,
                    GracefulShutdownTimeout = TimeSpan.FromSeconds(10),   // on shutdown: finish the running calls
                }.AddWorkflow<FulfilmentWorkflow>();
                foreach (var activity in services.CreateTemporalActivityDefinitions<FulfilmentActivities>()) options.AddActivity(activity);

                using var worker = new TemporalWorker(temporal, options);
                _log.LogInformation("The worker is connected to Temporal");
                await worker.ExecuteAsync(stoppingToken);   // survives a Temporal that goes away and comes back
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                _log.LogWarning("The worker cannot work, it tries again: {Reason}", ex.Message);
                await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
        }
    }
}
