using System.Buffers;

namespace SharpBind.Interop;

// Lists, sets and queues share [item count][items].
// createCollection callback creates collection from encoded sequence.
internal sealed class SequenceCodec<TCollection, TItem>(
    CopiedValueCodec<TItem> itemCodec,
    Func<List<TItem>, TCollection> createCollection,
    bool allowsNull) : CopiedValueCodec<TCollection>
    where TCollection : class, IEnumerable<TItem>
{
    internal override TCollection Read(ref CollectionReader reader)
    {
        int itemCount = reader.ReadCount(allowsNull);
        if (itemCount == -1)
        {
            return null!;
        }

        List<TItem> decodedItems = itemCodec.ReadItems(ref reader, itemCount);
        return createCollection(decodedItems);
    }

    internal override void Write(ArrayBufferWriter<byte> writer, TCollection value)
    {
        if (writer.TryWriteNull(value, allowsNull))
        {
            return;
        }

        IEnumerable<TItem> items = value;
        if (!items.TryGetNonEnumeratedCount(out int itemCount))
        {
            // A lazy sequence must be enumerated once before writing its count.
            TItem[] snapshot = items.ToArray();
            items = snapshot;
            itemCount = snapshot.Length;
        }

        writer.WriteCount(itemCount);
        itemCodec.WriteItems(writer, items, itemCount);
    }
}
