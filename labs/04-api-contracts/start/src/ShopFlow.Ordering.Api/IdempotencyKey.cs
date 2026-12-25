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
        // TODO Lab 04 (5): accept both forms and return the key without quotes. Refuse what is empty, longer than MaxLength, or
        //                  contains anything but printable ASCII; also refuse spaces, quotes, backslashes and commas inside.
        key = header ?? "";
        return true;
    }

    /// <summary>What the key was used FOR. The same key with another method, path or body is a client bug, not a retry.</summary>
    public static byte[] Fingerprint(string method, string path, ReadOnlySpan<byte> body)
    {
        // TODO Lab 04 (5): a SHA-256 over method, path and body. An empty fingerprint makes every request look the same.
        return [];
    }
}
