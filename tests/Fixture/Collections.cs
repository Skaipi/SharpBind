using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using SharpBind;

namespace SharpBind.Fixture;

/// <summary>Copy collections of each supported scalar type.</summary>
[PythonExport(typeof(bool), Name = "CollectionsBool")]
[PythonExport(typeof(sbyte), Name = "CollectionsInt8")]
[PythonExport(typeof(byte), Name = "CollectionsUInt8")]
[PythonExport(typeof(short), Name = "CollectionsInt16")]
[PythonExport(typeof(ushort), Name = "CollectionsUInt16")]
[PythonExport(typeof(int), Name = "CollectionsInt32")]
[PythonExport(typeof(uint), Name = "CollectionsUInt32")]
[PythonExport(typeof(long), Name = "CollectionsInt64")]
[PythonExport(typeof(ulong), Name = "CollectionsUInt64")]
[PythonExport(typeof(float), Name = "CollectionsFloat32")]
[PythonExport(typeof(double), Name = "CollectionsFloat64")]
public static class CollectionValues<T> where T : notnull
{
    /// <summary>Copy a list.</summary>
    /// <param name="values">Items to copy.</param>
    [PythonExport] public static List<T> List(List<T> values) => values;
    /// <summary>Copy a dictionary.</summary>
    /// <param name="values">Entries to copy.</param>
    [PythonExport] public static Dictionary<string, T> Dictionary(Dictionary<string, T> values) => values;
    /// <summary>Copy a set.</summary>
    /// <param name="values">Items to copy.</param>
    [PythonExport] public static HashSet<T> Set(HashSet<T> values) => values;
}

/// <summary>Strings, nested collections and common collection abstractions.</summary>
public static class Collections
{
    /// <summary>Accept null and return an empty list in its place.</summary>
    /// <param name="values">Optional input items.</param>
    [PythonExport] public static List<int> AllowNullInput([AllowNull] List<int> values = null) => values ?? [];
    /// <summary>Reject null on input even though the result may be null.</summary>
    /// <param name="values">Required input items.</param>
    [PythonExport] public static List<int>? DisallowNullInput([DisallowNull] List<int>? values) => values;
    /// <summary>Copy nullable strings in a nullable list.</summary>
    /// <param name="values">Items to copy.</param>
    [PythonExport] public static List<string?>? Texts(List<string?>? values = null) => values;
    /// <summary>Require non-null strings.</summary>
    /// <param name="values">Items to copy.</param>
    [PythonExport] public static List<string> RequiredTexts(List<string> values) => values;
    /// <summary>Copy nullable dictionary values.</summary>
    /// <param name="values">Entries to copy.</param>
    [PythonExport] public static Dictionary<string, string?> TextDictionary(Dictionary<string, string?> values) => values;
    /// <summary>Copy nested nullable lists.</summary>
    /// <param name="values">Entries to copy.</param>
    [PythonExport] public static Dictionary<string, List<int>?>? Nested(Dictionary<string, List<int>?>? values = null) => values;
    /// <summary>Copy a nullable set.</summary>
    /// <param name="values">Items to copy.</param>
    [PythonExport] public static HashSet<string?>? TextSet(HashSet<string?>? values = null) => values;
    /// <summary>Copy sets nested in a list.</summary>
    /// <param name="values">Items to copy.</param>
    [PythonExport] public static List<HashSet<int>> Sets(List<HashSet<int>> values) => values;
    /// <summary>Copy dictionaries nested in a list.</summary>
    /// <param name="values">Items to copy.</param>
    [PythonExport] public static List<Dictionary<int, bool>> Dictionaries(List<Dictionary<int, bool>> values) => values;
    /// <summary>Copy an enumerable.</summary>
    /// <param name="values">Items to copy.</param>
    [PythonExport] public static IEnumerable<int> Enumerable(IEnumerable<int> values) => values.Select(value => value);
    /// <summary>Copy a list interface.</summary>
    /// <param name="values">Items to copy.</param>
    [PythonExport] public static IList<int> ListInterface(IList<int> values) => values;
    /// <summary>Copy a read-only list interface.</summary>
    /// <param name="values">Items to copy.</param>
    [PythonExport] public static IReadOnlyList<int> ReadOnlyList(IReadOnlyList<int> values) => values;
    /// <summary>Copy a collection interface.</summary>
    /// <param name="values">Items to copy.</param>
    [PythonExport] public static ICollection<int> CollectionInterface(ICollection<int> values) => values;
    /// <summary>Copy a read-only collection interface.</summary>
    /// <param name="values">Items to copy.</param>
    [PythonExport] public static IReadOnlyCollection<int> ReadOnlyCollectionInterface(IReadOnlyCollection<int> values) => values;
    /// <summary>Copy a queue in dequeue order.</summary>
    /// <param name="values">Items to copy.</param>
    [PythonExport] public static Queue<int> Queue(Queue<int> values) => values;
    /// <summary>Copy a stack in pop order.</summary>
    /// <param name="values">Items to copy.</param>
    [PythonExport] public static Stack<int> Stack(Stack<int> values) => values;
    /// <summary>Copy a linked list.</summary>
    /// <param name="values">Items to copy.</param>
    [PythonExport] public static LinkedList<int> LinkedList(LinkedList<int> values) => values;
    /// <summary>Copy a collection wrapper.</summary>
    /// <param name="values">Items to copy.</param>
    [PythonExport] public static Collection<int> Collection(Collection<int> values) => values;
    /// <summary>Copy a read-only collection wrapper.</summary>
    /// <param name="values">Items to copy.</param>
    [PythonExport] public static ReadOnlyCollection<int> ReadOnlyCollection(ReadOnlyCollection<int> values) => values;
    /// <summary>Copy a set interface.</summary>
    /// <param name="values">Items to copy.</param>
    [PythonExport] public static ISet<int> SetInterface(ISet<int> values) => values;
    /// <summary>Copy a read-only set interface.</summary>
    /// <param name="values">Items to copy.</param>
    [PythonExport] public static IReadOnlySet<int> ReadOnlySet(IReadOnlySet<int> values) => values;
    /// <summary>Copy a sorted set.</summary>
    /// <param name="values">Items to copy.</param>
    [PythonExport] public static SortedSet<int> SortedSet(SortedSet<int> values) => values;
    /// <summary>Copy a dictionary interface.</summary>
    /// <param name="values">Entries to copy.</param>
    [PythonExport] public static IDictionary<int, string> DictionaryInterface(IDictionary<int, string> values) => values;
    /// <summary>Copy a read-only dictionary interface.</summary>
    /// <param name="values">Entries to copy.</param>
    [PythonExport] public static IReadOnlyDictionary<int, string> ReadOnlyDictionaryInterface(IReadOnlyDictionary<int, string> values) => values;
    /// <summary>Copy a sorted dictionary.</summary>
    /// <param name="values">Entries to copy.</param>
    [PythonExport] public static SortedDictionary<int, string> SortedDictionary(SortedDictionary<int, string> values) => values;
    /// <summary>Copy a sorted list as a dictionary.</summary>
    /// <param name="values">Entries to copy.</param>
    [PythonExport] public static SortedList<int, string> SortedList(SortedList<int, string> values) => values;
    /// <summary>Copy a read-only dictionary wrapper.</summary>
    /// <param name="values">Entries to copy.</param>
    [PythonExport] public static ReadOnlyDictionary<int, string> ReadOnlyDictionary(ReadOnlyDictionary<int, string> values) => values;
    /// <summary>Return an invalid non-null collection result.</summary>
    [PythonExport] public static List<int> InvalidResult() => null!;
    /// <summary>Return an invalid non-null element.</summary>
    [PythonExport] public static List<string> InvalidElement() => [null!];
}

/// <summary>Retain managed copies to test independence in both directions.</summary>
[PythonExport]
public sealed class CollectionStore
{
    private readonly List<int> values;
    /// <summary>Keep the supplied list.</summary>
    /// <param name="values">Items to keep.</param>
    [PythonExport] public CollectionStore(List<int> values) => this.values = values;
    /// <summary>Return the retained managed list.</summary>
    [PythonExport] public List<int> Values() => values;
    /// <summary>Append an item to the retained managed list.</summary>
    /// <param name="value">Item to append.</param>
    [PythonExport] public void Add(int value) => values.Add(value);
}
