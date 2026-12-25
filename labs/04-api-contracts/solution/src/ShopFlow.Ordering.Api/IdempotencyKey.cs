using System.Security.Cryptography;
using System.Text;

namespace ShopFlow.Ordering.Api;

public static class IdempotencyKey
{
    public const string Header = "Idempotency-Key";
    public const int MaxLength = 255;

    /// <summary>
    /// The IETF draft sends a quoted string ("8e03…"), Stripe and many clients send it bare. Both mean the same key.
    /// </summary>
    public static bool TryParse(string? header, out string key)
    {
        key = header?.Trim() ?? "";
        if (key.Length >= 2 && key[0] == '"' && key[^1] == '"') key = key[1..^1];
        return key.Length is > 0 and <= MaxLength && key.All(c => c is > ' ' and <= '~' and not ('"' or '\\' or ','));
    }

    /// <summary>What the key was used FOR. The same key with another method, path or body is a client bug, not a retry.</summary>
    public static byte[] Fingerprint(string method, string path, ReadOnlySpan<byte> body)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(Encoding.UTF8.GetBytes($"{method}\n{path}\n"));
        hash.AppendData(body);
        return hash.GetHashAndReset();
    }
}
