# Understanding collection codecs

For an application export, declare the collection you want and annotate the method:

```csharp
using SharpBind;

public static class Numbers
{
    [PythonExport]
    public static List<int> Echo(List<int> values) => values;
}
```

The generator builds the codecs automatically. You normally work with the C# collection
and its Python equivalent. The types in `SharpBind.Interop` exist so generated native
exports, which compile in another assembly, can call the shared implementation.

## How the generator describes a collection

`SortedSet<int>` and `IReadOnlySet<int>` share a `LogicalType`. Both describe a set
of integers. Their `BindingType` records how to pass the bytes across the native
boundary and how to construct the declared managed type. For example, the generator
constructs a `SortedSet<int>` for the first parameter and a `HashSet<int>` for the second.

`TypeMapping` maps each item and key once. The collection binding uses those same
children's logical types to describe its contents. Python annotations can then use
the logical type alone, while the native emitter has the construction details.

## What a codec describes

A `CopiedValueCodec<T>` describes how one value of `T` is encoded and decoded.
Container codecs compose other codecs: a list has an item codec; a dictionary has
a key codec and a value codec. The generator creates this composition once as a
static field. Calls reuse it, with a separate reader or writer for each invocation.

For example, the generated machinery for a list of integers is equivalent to:

```csharp
using SharpBind.Interop;

var integerCodec = CollectionCodecs.Scalar<int>();
var listCodec = CollectionCodecs.Sequence<List<int>, int>(
    item: integerCodec,
    construct: static items => items,
    nullable: false);
```

The three arguments answer three questions:

- How is each item encoded? As a fixed-width integer.
- What managed container should decoding return? The decoded list itself.
- Is a null container permitted? No.

The construction callback supplies the container type without runtime reflection.
For a `HashSet<int>`, the item codec is identical and the callback constructs
`new HashSet<int>(items)`. The list callback returns `items` directly to avoid copying
the final decoded list into another list.

A dictionary can use that list codec as its value codec:

```csharp
var dictionaryCodec = CollectionCodecs.Dictionary<
    Dictionary<string, List<int>>, string, List<int>>(
        key: CollectionCodecs.String(nullable: false),
        value: listCodec,
        construct: static entries => entries,
        nullable: false);
```

This describes the entire nested type through composition. The schema supplies
the same type information to Python, so individual items need no type tags.

## Where the implementation lives

Paths below are relative to `src/SharpBind/Interop`.

| File | Responsibility |
| --- | --- |
| `CollectionCodecs.cs` | Small factories that compose codecs for generated exports |
| `CopiedValueCodec.cs` | Shared contract and default item operations |
| `CollectionReader.cs` | Bounds checks and a cursor over input bytes |
| `Collections/CollectionWriterExtensions.cs` | Count headers and null markers |
| `Collections/ScalarCodec.cs` | Fixed-width primitives and optimized block copies |
| `Collections/StringCodec.cs` | Strict UTF-8 strings |
| `Collections/SequenceCodec.cs` | Counts, items and construction of sequence containers |
| `Collections/DictionaryCodec.cs` | Key/value columns and dictionary construction |
| `CopiedValues.cs` | Call boundary, native result allocation and buffer release |

`CollectionCodecs.cs` is the entry point for reading the design. Follow a factory
to its implementation when you need to understand one encoding rule.

## Single values and blocks of items

| Operation | Meaning |
| --- | --- |
| `Read` / `Write` | Process one value, including its header if it has one |
| `ReadItems` / `WriteItems` | Process items whose count was already handled by their container |
| `SkipItems` | Advance past items without retaining them |
| `WriteSelectedItems` | Select and write a dictionary column without creating a separate column array |

Scalar codecs override block operations to copy contiguous memory. Other codecs
can use the element-wise defaults. `MinimumEncodedSize` allows the reader to reject
impossible counts before allocating a result container.

The managed sequence reader reads the count, reads that many items,
and passes the independently owned list to the construction callback. The write path
obtains the count, writes it, and delegates item encoding to the item codec.
Lazy sequences need one snapshot to obtain their count; existing lists and other
countable sequences do not need that snapshot.

The Python encoder uses the same count for the header and the final size check.
For iterators without a known length it reserves space for the count, encodes each
item as it arrives, and fills in the header when enumeration finishes.

## Why dictionary decoding has two cursors

The dictionary payload is `[entry count][all keys][all values]`.
`DictionaryCodec` copies the reader cursor at the start of the keys, then advances
the original cursor past the keys to the values. Each loop reads a key from the
first cursor and a value from the second cursor and inserts the pair into the final
dictionary. Copying this cursor copies only a span descriptor; it does not copy
the underlying bytes or allocate key/value arrays.

The reader is passed by `ref` so nested codecs advance their caller's cursor.
The original cursor finishes after the values, ready for the next enclosing item.

## Nullability

The `nullable` factory argument controls whether `-1` is accepted as a null marker.
It applies to that codec's value, so a nullable list and nullable list items are
independent choices.

`CollectionCodecs.Nullable(codec)` only adjusts the C# nullable reference annotation
of an existing codec. It returns the same object and changes no runtime behavior:

```csharp
var nullableStringCodec = CollectionCodecs.Nullable(
    CollectionCodecs.String(nullable: true));
```

The inner argument enables null strings; the outer call exposes the type as
`CopiedValueCodec<string?>` to generated C#. Keeping this distinction avoids a
runtime wrapper for a compile-time annotation.

The [ABI maintenance guide](abi-maintenance.md#copied-collection-buffers) specifies
the exact payload format and ownership rules shared with Python.
