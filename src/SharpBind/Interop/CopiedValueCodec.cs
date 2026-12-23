using System.Buffers;

namespace SharpBind.Interop;

/// <summary>Describes how one managed value is read from and written to a collection buffer.</summary>
/// <remarks>
/// Generated exports obtain instances from CollectionCodecs. Read and Write process
/// one value; item operations process a block whose count has already been handled
/// by the enclosing container. Primitive codecs override these operations for bulk
/// copying, while string and container codecs can compose the element-wise defaults.
/// </remarks>
[System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
public abstract class CopiedValueCodec<T>
{
    internal abstract T Read(ref CollectionReader reader);
    internal abstract void Write(ArrayBufferWriter<byte> writer, T value);

    // Strings and containers always begin with an eight-byte length or count.
    internal virtual int MinimumEncodedSize => sizeof(long);

    internal virtual List<T> ReadItems(ref CollectionReader reader, int itemCount)
    {
        reader.EnsureItemsAvailable(itemCount, MinimumEncodedSize);
        var items = new List<T>(itemCount);
        for (int i = 0; i < itemCount; i++)
        {
            items.Add(Read(ref reader));
        }
        return items;
    }

    // Dictionary decoding uses this to locate the value block before reading keys.
    // Scalar and string codecs advance the cursor without constructing values.
    internal virtual void SkipItems(ref CollectionReader reader, int itemCount)
    {
        for (int i = 0; i < itemCount; i++)
        {
            Read(ref reader);
        }
    }

    internal virtual void WriteItems(ArrayBufferWriter<byte> writer, IEnumerable<T> items, int expectedCount)
    {
        int writtenCount = 0;
        foreach (var item in items)
        {
            Write(writer, item);
            writtenCount++;
        }
        ValidateItemCount(writtenCount, expectedCount);
    }

    // Select a dictionary column from its pair snapshot without creating another array.
    internal virtual void WriteSelectedItems<TSource>(ArrayBufferWriter<byte> writer,
        ReadOnlySpan<TSource> sourceItems, Func<TSource, T> selectItem)
    {
        foreach (var sourceItem in sourceItems)
        {
            Write(writer, selectItem(sourceItem));
        }
    }

    internal static void ValidateItemCount(int actualCount, int expectedCount)
    {
        if (actualCount != expectedCount)
        {
            throw new InvalidOperationException("Collection changed size during encoding.");
        }
    }
}
