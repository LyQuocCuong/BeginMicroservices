using Xunit.Sdk;
using Xunit.v3;

[assembly: Parallelization(Mode = ParallelMode.None)]
[assembly: TestCollectionOrderer(typeof(ShopFlow.Lab18.Tests.ContractsFirst))]

namespace ShopFlow.Lab18.Tests;

/// <summary>
/// The tests of three services live in one project here, to keep the lab small. In real life each service has its own repository.
/// Classes named "...Contract" write the pact files, so they run before the classes that read them.
/// </summary>
public sealed class ContractsFirst : ITestCollectionOrderer
{
    public IReadOnlyCollection<TTestCollection> OrderTestCollections<TTestCollection>(IReadOnlyCollection<TTestCollection> collections)
        where TTestCollection : ITestCollection =>
        [.. collections.OrderBy(c => c.TestCollectionDisplayName.Contains("Contract (") ? 0 : 1).ThenBy(c => c.TestCollectionDisplayName, StringComparer.Ordinal)];
}
