using System.Buffers;

namespace SharpBind.Interop;

// Wire layout: [entry count][all keys][all values]. Both columns use the same count.
// createCollection callback creates collection from encoded sequences.
internal sealed class DictionaryCodec<TCollection, TKey, TValue>(
    CopiedValueCodec<TKey> keyCodec,
    CopiedValueCodec<TValue> valueCodec,
    Func<Dictionary<TKey, TValue>, TCollection> createCollection,
    bool allowsNull) : CopiedValueCodec<TCollection>
    where TCollection : class, IEnumerable<KeyValuePair<TKey, TValue>>
    where TKey : notnull
{
    internal override TCollection Read(ref CollectionReader reader)
    {
        int entryCount = reader.ReadCount(allowsNull);
        if (entryCount == -1)
        {
            return null!;
        }

        // Copying the cursor does not copy bytes. Keep one cursor at the keys and
        // advance the caller's cursor to the values, then read matching entries.
        var keyReader = reader;
        keyCodec.SkipItems(ref reader, entryCount);
        reader.EnsureItemsAvailable(entryCount, valueCodec.MinimumEncodedSize);

        var decodedEntries = new Dictionary<TKey, TValue>(entryCount);
        for (int i = 0; i < entryCount; i++)
        {
            TKey key = keyCodec.Read(ref keyReader);
            TValue value = valueCodec.Read(ref reader);
            decodedEntries.Add(key, value);
        }
        return createCollection(decodedEntries);
    }

    internal override void Write(ArrayBufferWriter<byte> writer, TCollection value)
    {
        if (writer.TryWriteNull(value, allowsNull))
        {
            return;
        }

        // Snapshot pairs once to preserve association across both column writes.
        // Each selector writes into the buffer without allocating a column array.
        KeyValuePair<TKey, TValue>[] entries = value.ToArray();
        writer.WriteCount(entries.Length);
        keyCodec.WriteSelectedItems<KeyValuePair<TKey, TValue>>(writer, entries, static entry => entry.Key);
        valueCodec.WriteSelectedItems<KeyValuePair<TKey, TValue>>(writer, entries, static entry => entry.Value);
    }
}
