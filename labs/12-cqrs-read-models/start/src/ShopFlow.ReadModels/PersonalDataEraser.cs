using MongoDB.Driver;

namespace ShopFlow.ReadModels;

/// <param name="KeyDestroyed">False when the customer had no key (any more).</param>
/// <param name="Documents">Documents cleaned, over all generations.</param>
public sealed record Erasure(bool KeyDestroyed, long Documents);

/// <summary>
/// "Delete my data." Orders stay (accounting needs them), the person disappears from them. Safe to repeat: run it again after a while
/// to catch an order that was on its way during the first run.
/// </summary>
public sealed class PersonalDataEraser(ReadModelSet models)
{
    public async Task<Erasure> EraseAsync(string customerId, CancellationToken ct = default)
    {
        // TODO Lab 12 (7): the data is in three places: encrypted in the events, readable in MongoDB, readable in Elasticsearch.
        //   - The events cannot be changed. What makes them unreadable (PersonalDataVault)? Why should that be the FIRST step?
        //   - Clean the documents of every generation (models.GenerationsAsync), not only of the live one. PersonalData.Erased has the values.
        //   - Raise the Revision too, then write the cleaned documents to the index. What would happen without a higher revision?
        var generations = await models.GenerationsAsync(ct);
        throw new NotImplementedException("TODO Lab 12 (7)");
    }
}
