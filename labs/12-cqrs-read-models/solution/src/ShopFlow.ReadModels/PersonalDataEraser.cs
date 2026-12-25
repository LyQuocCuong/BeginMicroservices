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
        // First the key: from now on neither a replay nor a new generation can bring the data back.
        var destroyed = await models.Vault.DestroyKeyAsync(customerId, ct);

        // Then every copy that was already decrypted, in EVERY generation, not only the live one.
        long documents = 0;
        foreach (var generation in await models.GenerationsAsync(ct))
        {
            var orders = models.Store(generation).Orders;
            var update = Builders<OrderView>.Update
                .Set(o => o.CustomerName, PersonalData.Erased.Name).Set(o => o.Phone, PersonalData.Erased.Phone).Set(o => o.Address, PersonalData.Erased.Address)
                .Inc(o => o.Revision, 1);       // a consumer that holds the old document fails its write; Elasticsearch accepts ours
            documents += (await orders.UpdateManyAsync(o => o.CustomerId == customerId, update, cancellationToken: ct)).ModifiedCount;
            foreach (var chunk in (await orders.Find(o => o.CustomerId == customerId).ToListAsync(ct)).Chunk(500))
                await models.Index(generation).SaveAsync(chunk, ct);
        }
        return new Erasure(destroyed, documents);
    }
}
