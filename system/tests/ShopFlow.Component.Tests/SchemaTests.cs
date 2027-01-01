using ShopFlow.Tests;

namespace ShopFlow.Component.Tests;

public sealed class SchemaTests(Stores stores)
{
    /// <summary>
    /// Kubernetes starts all pods of a service at the same moment. "IF NOT EXISTS" does not help then: both look, both create, one fails. It
    /// tried again and all was well, but the log said "Database is not reachable yet", and that sends people in the wrong direction.
    /// </summary>
    [Fact]
    public async Task Many_pods_that_start_together_on_an_empty_database_do_not_disturb_each_other()
    {
        var ct = TestContext.Current.CancellationToken;
        for (var round = 0; round < 3; round++)
        {
            var database = await stores.NewDatabaseAsync(ct);
            var pods = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Task.Run(() => ServiceHost.For<Catalog.ProductStore>(null,
                ("ConnectionStrings:database", database), ("ConnectionStrings:redis", stores.Redis.GetConnectionString())), ct)));
            try
            {
                foreach (var pod in pods) await pod.ReadyAsync(ct);
                pods.Sum(pod => pod.Logs.Entries.Count(e => e.Category.EndsWith("SchemaInitializer") && e.Fields.ContainsKey("Reason"))).ShouldBe(0);
            }
            finally { foreach (var pod in pods) pod.Dispose(); }
        }
    }
}
