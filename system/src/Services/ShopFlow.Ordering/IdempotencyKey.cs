using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ShopFlow.Ordering;

/// <summary>"The same request again" (Lab 04): the customer's key, and a fingerprint of what the key was used FOR.</summary>
public sealed record IdempotencyKey(string CustomerId, string Value, byte[] Fingerprint)
{
    public const string Header = "Idempotency-Key";
    private const int MaxLength = 255;

    /// <summary>Nulls are left out, so that a new optional field does not change the fingerprint of requests that do not use it.</summary>
    private static readonly JsonSerializerOptions Canonical = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    /// <summary>Null when the header is missing or not usable. The IETF draft quotes the key, many clients do not: both mean the same.</summary>
    public static IdempotencyKey? From(string customerId, string? header, PlaceOrderRequest request)
    {
        var key = header?.Trim() ?? "";
        if (key.Length >= 2 && key[0] == '"' && key[^1] == '"') key = key[1..^1];
        return key.Length is > 0 and <= MaxLength && key.All(c => c is > ' ' and <= '~' and not '"')
            ? new(customerId, key, SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(request, Canonical)))
            : null;
    }

    /// <summary>
    /// The id of the order is computed, not drawn. When the first attempt dies after reserving stock, the customer's retry
    /// has the SAME order id, so Inventory answers "you already have it" instead of taking the stock twice.
    /// </summary>
    public Guid ToOrderId()
    {
        var hash = SHA256.HashData([.. Encoding.UTF8.GetBytes($"{CustomerId}\n{Value}\n"), .. Fingerprint]).AsSpan(0, 16);
        hash[6] = (byte)((hash[6] & 0x0F) | 0x80);   // UUID version 8: "made by my own rule" (RFC 9562)
        hash[8] = (byte)((hash[8] & 0x3F) | 0x80);
        return new Guid(hash, bigEndian: true);
    }
}
