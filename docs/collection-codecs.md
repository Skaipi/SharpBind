# Collection codecs

SharpBind passes collections by value. Each side owns its own objects, so
even a method that returns its argument produces a new Python container.
One byte buffer and its length describe the entire collection, including
any nested values.

A **codec** defines how to encode and decode a value in that buffer. SharpBind
derives the codecs from the exported signature. Application authors only need
to [choose a supported collection type](supported-types.md#collections).

## One type description, two uses

Two C# declarations can have the same Python interface and require different
managed objects. For example, `IReadOnlySet<int>` and `SortedSet<int>` both
accept an iterable of integers and produce a Python `set`. On input, SharpBind
constructs a `HashSet<int>` for the interface and a `SortedSet<int>` for the
concrete declaration.

The generator represents the shared contract as a tree of **logical types**.
Each container describes its kind, its item type and, for a dictionary, its key
type. Nullability belongs to each node. A **binding type** adds the native
representation and the rule for constructing the declared C# type.

Python interprets the buffer using the type descriptions in the wrapper's
schema. The native export uses the same tree to compose a `CopiedValueCodec<T>`
for the declared type. A sequence needs an item codec, and a dictionary needs
both key and value codecs. The generator supplies concrete generic arguments
at build time so Native AOT can compile these combinations without runtime
type discovery. Calls reuse the codecs but have independent read positions
and output buffers.

## How nested values stay distinct

Consider `Dictionary<string, List<int>?>?`. Each branch of the type tree
describes the values allowed at that position.

```mermaid
flowchart TD
    dictionary["Nullable dictionary"] -->|key| keyType["Non-null string"]
    dictionary -->|value| sequence["Nullable list"]
    sequence -->|item| integer["32-bit signed integer"]
```

The dictionary can be absent, and each key can independently map to an
absent list. Python can therefore distinguish all four of these cases.

| Python value | Meaning |
| --- | --- |
| `None` | No dictionary |
| `{}` | A dictionary with no entries |
| `{"east": None}` | One entry with no list |
| `{"east": []}` | One entry with an empty list |

The schema supplies the element types, so individual items need no type tags.
A container supplies the count for its whole block of items. A nested container
has its own count, and a string has a byte length. Each codec must consume
exactly its value so the enclosing codec can find the next sibling.

The distinction also matters in generated C#. The `nullable` argument of a
codec factory controls whether it accepts and writes the null marker.
`CollectionCodecs.Nullable` only changes the C# reference annotation on the
existing codec. Applying that annotation alone cannot enable null values.

## Preserving order and association

A sequence represents the order in which the caller observes its items.
For an input of `[3, 1, 2]`, both `Queue<int>.Dequeue()` and `Stack<int>.Pop()`
must return `3` first. The queue accepts the decoded order directly. The stack
constructor pushes each item, so the binding reverses the items before
construction. Both use the same bytes.

A dictionary stores all keys followed by all values. Entry *i* pairs key *i*
with value *i*. Both writers capture the pairs once because two independent
enumerations could disagree about order. The managed reader uses two positions
in the same buffer, one in each block. This lets it insert complete pairs
directly into the dictionary without allocating separate key and value arrays.

An incorrect count can make the next value look like part of the current one.
The writer checks a known count against the number of items produced. For a
one-pass Python iterable, it fills in the count after encoding. A managed
sequence with no known count is materialized once. Neither approach requires a
second pass over a potentially exhausted iterator.

## Avoiding intermediate copies

The current codecs avoid intermediate copies where storage and enumeration
order agree. A fixed-width scalar block can go directly into the decoded
list's storage. In the other direction the writer can read an exact `List<T>`
as a contiguous block. A derived list can override enumeration order, so
the writer must enumerate it instead.

The Python encoder appends scalar blocks directly from existing buffers.
Passing a ctypes array over the encoded bytes directly to the native call
avoids a reference cycle that would delay release of the input bytes.
For results, the managed writer copies the completed payload into a separate
native allocation so that it survives the call.

Python can decode scalar blocks through temporary views of the native result.
A view that escapes through an exception traceback can outlive the allocation.
Release every view on both success and failure before freeing the buffer.
The [ABI reference](abi-maintenance.md#copied-collection-buffers) specifies
the layout, validation rules and release responsibilities.

## Adding a managed collection type

First decide whether the new declaration represents an existing list, set or
dictionary. If it does, keep the Python contract and buffer format unchanged.

1. Map the generic definition in `TypeMapping` to the existing logical kind
   and a `CollectionConstruction` rule. Check that the constructed object is
   assignable to the declared parameter type.
2. If the existing rules cannot construct it, extend the construction logic in
   `NativeEmitter`. Keep ordering and comparer behavior explicit. Reuse the
   existing item codecs through `CollectionCodecs`.
3. Test the mapping and construction in `tests/SharpBind.Tests/CollectionTests.cs`.
   Check the installed Python API in `tests/integration/test_collections.py`.
   Include a case where an incorrect construction rule would be visible, such as
   distinct first and last items for a stack.

A new encoding also changes how both runtimes interpret the same bytes. Update
the managed codecs in `SharpBind.Interop` and the Python implementation in
`_collections.py` together. Check the actual bytes in each direction as well
as round trips. A reader and writer that share the same mistake can otherwise
hide a format change.
