using System.Buffers.Binary;
using System.Buffers.Text;

namespace ShopFlow.Ordering.Api;

/// <summary>
/// The position of the last row a client has seen. It needs BOTH sort columns: two orders can share a timestamp.
/// Clients get it as opaque text, so the format can change without a new API version.
/// </summary>
public sealed record Cursor(DateTimeOffset CreatedAt, Guid Id)
{
    private const byte Format = 1;

    public string Encode()
    {
        Span<byte> bytes = stackalloc byte[25];
        bytes[0] = Format;
        BinaryPrimitives.WriteInt64BigEndian(bytes[1..], CreatedAt.UtcTicks);
        Id.TryWriteBytes(bytes[9..]);
        return Base64Url.EncodeToString(bytes);
    }

    public static bool TryDecode(string text, out Cursor? cursor)
    {
        cursor = null;
        Span<byte> bytes = stackalloc byte[25];
        if (!Base64Url.IsValid(text, out var length) || length != bytes.Length) return false;
        Base64Url.DecodeFromChars(text, bytes);
        var ticks = BinaryPrimitives.ReadInt64BigEndian(bytes[1..]);
        if (bytes[0] != Format || ticks < 0 || ticks > DateTimeOffset.MaxValue.Ticks) return false;
        cursor = new Cursor(new DateTimeOffset(ticks, TimeSpan.Zero), new Guid(bytes[9..]));
        return true;
    }
}
