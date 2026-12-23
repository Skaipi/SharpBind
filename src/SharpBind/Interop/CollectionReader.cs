using System.Buffers.Binary;

namespace SharpBind.Interop;

// A bounded cursor over call-owned bytes. ReadBytes advances this cursor and
// returns a view of the original storage; it never allocates or copies payloads.
internal ref struct CollectionReader(ReadOnlySpan<byte> data)
{
    private ReadOnlySpan<byte> remainingBytes = data;
    internal int RemainingBytes => remainingBytes.Length;

    internal ReadOnlySpan<byte> ReadBytes(int byteCount)
    {
        if (byteCount < 0 || byteCount > remainingBytes.Length)
        {
            throw new ArgumentException("Truncated copied collection data.");
        }
        var bytes = remainingBytes[..byteCount];
        remainingBytes = remainingBytes[byteCount..];
        return bytes;
    }

    internal int ReadCount(bool allowsNull)
    {
        long count = BinaryPrimitives.ReadInt64LittleEndian(ReadBytes(sizeof(long)));
        if (count == -1 && allowsNull)
        {
            return -1;
        }
        if (count < 0 || count > Array.MaxLength || count > RemainingBytes)
        {
            throw new ArgumentException("Invalid copied collection length.");
        }
        return (int)count;
    }

    internal void EnsureItemsAvailable(int itemCount, int minimumItemSize)
    {
        if (itemCount > RemainingBytes / minimumItemSize)
        {
            throw new ArgumentException("Truncated copied collection data.");
        }
    }

    internal ReadOnlySpan<byte> ReadItemBytes(int itemCount, int itemSize)
    {
        EnsureItemsAvailable(itemCount, itemSize);
        return ReadBytes(itemCount * itemSize);
    }
}
