using System.Buffers;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace SharpBind.Interop;

// Primitive values have no individual headers. Their enclosing container supplies
// the count, so an entire numeric block can be copied or filled in one operation.
internal sealed class ScalarCodec<T> : CopiedValueCodec<T> where T : unmanaged
{
    private static readonly int ElementSize = Unsafe.SizeOf<T>();
    internal override int MinimumEncodedSize => ElementSize;

    internal override T Read(ref CollectionReader reader)
    {
        var encodedBytes = reader.ReadBytes(ElementSize);
        ValidateBooleanBytes(encodedBytes);
        return MemoryMarshal.Read<T>(encodedBytes);
    }

    internal override void Write(ArrayBufferWriter<byte> writer, T value)
    {
        MemoryMarshal.Write(writer.GetSpan(ElementSize), in value);
        writer.Advance(ElementSize);
    }

    internal override List<T> ReadItems(ref CollectionReader reader, int itemCount)
    {
        var encodedBytes = reader.ReadItemBytes(itemCount, ElementSize);
        ValidateBooleanBytes(encodedBytes);

        var items = new List<T>(itemCount);
        // AsSpan exposes Count elements. Set that count before filling the final
        // list storage, avoiding an intermediate array and a second copy.
        CollectionsMarshal.SetCount(items, itemCount);
        var destinationBytes = MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(items));
        encodedBytes.CopyTo(destinationBytes);
        return items;
    }

    internal override void SkipItems(ref CollectionReader reader, int itemCount)
    {
        reader.ReadItemBytes(itemCount, ElementSize);
    }

    internal override void WriteItems(ArrayBufferWriter<byte> writer, IEnumerable<T> items, int expectedCount)
    {
        // Reserve a complete block to avoid repeated growth during a bulk write.
        int byteCount = checked(expectedCount * ElementSize);
        var destinationBytes = writer.GetSpan(byteCount)[..byteCount];
        CopyItemsToBuffer(items, destinationBytes, expectedCount);
        writer.Advance(byteCount);
    }

    internal override void WriteSelectedItems<TSource>(ArrayBufferWriter<byte> writer,
        ReadOnlySpan<TSource> sourceItems, Func<TSource, T> selectItem)
    {
        int byteCount = checked(sourceItems.Length * ElementSize);
        var destinationItems = MemoryMarshal.Cast<byte, T>(writer.GetSpan(byteCount)[..byteCount]);
        for (int i = 0; i < sourceItems.Length; i++)
        {
            destinationItems[i] = selectItem(sourceItems[i]);
        }
        writer.Advance(byteCount);
    }

    private static void CopyItemsToBuffer(IEnumerable<T> items, Span<byte> destinationBytes, int expectedCount)
    {
        // A derived list can enumerate in a different order than its storage.
        if (items.GetType() == typeof(List<T>))
        {
            CopyContiguousItems(CollectionsMarshal.AsSpan((List<T>)items), destinationBytes, expectedCount);
        }
        else if (items is T[] array)
        {
            CopyContiguousItems(array, destinationBytes, expectedCount);
        }
        else
        {
            // Sets, queues and other countable sequences fill the reserved block
            // directly rather than allocating an array solely for encoding.
            var destinationItems = MemoryMarshal.Cast<byte, T>(destinationBytes);
            int writtenCount = 0;
            foreach (var item in items)
            {
                if (writtenCount == expectedCount)
                {
                    throw new InvalidOperationException("Collection changed size during encoding.");
                }
                destinationItems[writtenCount++] = item;
            }
            ValidateItemCount(writtenCount, expectedCount);
        }
    }

    private static void CopyContiguousItems(ReadOnlySpan<T> items, Span<byte> destinationBytes, int expectedCount)
    {
        ValidateItemCount(items.Length, expectedCount);
        MemoryMarshal.AsBytes(items).CopyTo(destinationBytes);
    }

    private static void ValidateBooleanBytes(ReadOnlySpan<byte> encodedBytes)
    {
        if (typeof(T) != typeof(bool))
        {
            return;
        }
        foreach (byte value in encodedBytes)
        {
            if (value > 1)
            {
                throw new ArgumentException("Boolean values must be 0 or 1.");
            }
        }
    }
}
