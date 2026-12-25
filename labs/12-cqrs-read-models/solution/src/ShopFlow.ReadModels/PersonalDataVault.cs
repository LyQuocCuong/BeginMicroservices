using System.Security.Cryptography;
using System.Text.Json;
using MongoDB.Bson.Serialization.Attributes;
using MongoDB.Driver;

namespace ShopFlow.ReadModels;

public sealed record PersonalData(string Name, string Phone, string Address)
{
    /// <summary>What everybody sees when the key of the customer is gone.</summary>
    public static readonly PersonalData Erased = new("(erased)", "", "");
}

/// <summary>
/// One encryption key per customer. Events carry only encrypted personal data, so deleting ONE key makes it unreadable in every
/// event, replica and backup of the topic: crypto-shredding. In production the keys belong to the Customers service and are
/// themselves encrypted by a KMS (Lab 28); here they are a MongoDB collection.
/// </summary>
public sealed class PersonalDataVault(IMongoDatabase database)
{
    private sealed record CustomerKey([property: BsonId] string CustomerId, byte[] Key);

    private readonly IMongoCollection<CustomerKey> _keys = database.GetCollection<CustomerKey>("customer_keys");

    public async Task<IReadOnlyDictionary<string, byte[]>> KeysAsync(IReadOnlyCollection<string> customers, CancellationToken ct = default) =>
        customers.Count == 0 ? new Dictionary<string, byte[]>()
            : (await _keys.Find(k => customers.Contains(k.CustomerId)).ToListAsync(ct)).ToDictionary(k => k.CustomerId, k => k.Key);

    public async Task<IReadOnlyDictionary<string, byte[]>> GetOrCreateKeysAsync(IReadOnlyCollection<string> customers, CancellationToken ct = default)
    {
        var known = await KeysAsync(customers, ct);
        List<CustomerKey> created = [.. customers.Except(known.Keys).Select(c => new CustomerKey(c, RandomNumberGenerator.GetBytes(32)))];
        if (created.Count == 0) return known;
        try { await _keys.InsertManyAsync(created, new InsertManyOptions { IsOrdered = false }, ct); }
        catch (MongoBulkWriteException<CustomerKey> e) when (e.WriteErrors.All(w => w.Category == ServerErrorCategory.DuplicateKey)) { }   // somebody was faster
        return await KeysAsync(customers, ct);
    }

    public async Task<bool> DestroyKeyAsync(string customerId, CancellationToken ct = default) =>
        (await _keys.DeleteOneAsync(k => k.CustomerId == customerId, ct)).DeletedCount == 1;

    /// <summary>nonce (12) + tag (16) + AES-GCM ciphertext. The customer id is authenticated: the bytes cannot be moved to another customer.</summary>
    public static byte[] Seal(byte[] key, string customerId, PersonalData person)
    {
        var plain = JsonSerializer.SerializeToUtf8Bytes(person);
        var result = new byte[28 + plain.Length];
        RandomNumberGenerator.Fill(result.AsSpan(0, 12));
        using var aes = new AesGcm(key, 16);
        aes.Encrypt(result.AsSpan(0, 12), plain, result.AsSpan(28), result.AsSpan(12, 16), System.Text.Encoding.UTF8.GetBytes(customerId));
        return result;
    }

    public static PersonalData Open(byte[]? key, string customerId, byte[]? data)
    {
        if (key is null || data is null) return PersonalData.Erased;
        var plain = new byte[data.Length - 28];
        using var aes = new AesGcm(key, 16);
        try { aes.Decrypt(data.AsSpan(0, 12), data.AsSpan(28), data.AsSpan(12, 16), plain, System.Text.Encoding.UTF8.GetBytes(customerId)); }
        // The customer came back after an erasure and has a NEW key: the old events stay unreadable.
        catch (AuthenticationTagMismatchException) { return PersonalData.Erased; }
        return JsonSerializer.Deserialize<PersonalData>(plain)!;
    }
}
