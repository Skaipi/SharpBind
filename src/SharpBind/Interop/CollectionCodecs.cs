namespace SharpBind.Interop;

/// <summary>Builds the typed collection codecs used by generated native exports.</summary>
/// <remarks>
/// Applications expose supported collection types in their method signatures; the
/// generator composes these codecs automatically. These factories are public so
/// generated code in another assembly can call them without reflection.
/// </remarks>
/// <example>
/// A list codec combines the element format with a function that creates the
/// declared managed collection from decoded items:
/// <code><![CDATA[
/// var codec = CollectionCodecs.Sequence<List<int>, int>(
///     CollectionCodecs.Scalar<int>(),
///     static items => items,
///     nullable: false);
/// ]]></code>
/// </example>
[System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
public static class CollectionCodecs
{
    /// <summary>Encodes a supported primitive as fixed-width native-order bytes.</summary>
    public static CopiedValueCodec<T> Scalar<T>() where T : unmanaged => new ScalarCodec<T>();

    /// <summary>Encodes a string as its UTF-8 byte count followed by its UTF-8 bytes.</summary>
    /// <param name="nullable">Whether the null marker is permitted.</param>
    public static CopiedValueCodec<string> String(bool nullable) => new StringCodec(nullable);

    /// <summary>Exposes the same codec with a nullable reference type annotation.</summary>
    /// <remarks>
    /// This does not change the encoding or enable null values. The original
    /// codec must already permit null through its nullable factory argument.
    /// Nullable reference annotations have no runtime representation, so this
    /// returns the same instance rather than allocating a wrapper.
    /// </remarks>
    public static CopiedValueCodec<T?> Nullable<T>(CopiedValueCodec<T> value) where T : class => value!;

    /// <summary>Combines an item codec with construction of a list, set or other sequence.</summary>
    /// <param name="item">The codec for each sequence item.</param>
    /// <param name="construct">Creates the declared collection from independently owned decoded items.</param>
    /// <param name="nullable">Whether the collection itself may be null.</param>
    public static CopiedValueCodec<TCollection> Sequence<TCollection, TItem>(
        CopiedValueCodec<TItem> item, Func<List<TItem>, TCollection> construct, bool nullable)
        where TCollection : class, IEnumerable<TItem> => new SequenceCodec<TCollection, TItem>(item, construct, nullable);

    /// <summary>Combines key and value codecs with construction of a dictionary.</summary>
    /// <param name="key">The codec for each key.</param>
    /// <param name="value">The codec for each value.</param>
    /// <param name="construct">Creates the declared collection from independently owned decoded entries.</param>
    /// <param name="nullable">Whether the dictionary itself may be null.</param>
    public static CopiedValueCodec<TCollection> Dictionary<TCollection, TKey, TValue>(
        CopiedValueCodec<TKey> key, CopiedValueCodec<TValue> value,
        Func<Dictionary<TKey, TValue>, TCollection> construct, bool nullable)
        where TCollection : class, IEnumerable<KeyValuePair<TKey, TValue>>
        where TKey : notnull => new DictionaryCodec<TCollection, TKey, TValue>(key, value, construct, nullable);
}
