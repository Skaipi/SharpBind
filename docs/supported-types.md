# Supported types

The C# signature determines which Python values a method accepts, what it
returns and whether the two languages share storage. These rules apply to
exported constructors and methods after generic specialization.

| If the method needs… | Declare in C# | Python result |
| --- | --- | --- |
| A number, Boolean or text | A [scalar or string](#scalars-and-strings) | `int`, `float`, `bool` or `str` |
| A snapshot of structured data | A supported [collection](#collections) | `list`, `set` or `dict` |
| An independent numeric vector | `T[]` | One-dimensional NumPy array |
| Read access during one call | `ReadOnlyTensorView<T>` | Input only |
| In-place updates during one call | `TensorView<T>` | Input only |
| Shared storage that can outlive a call | `Tensor<T>` | NumPy array sharing the storage |
| No return value | `void` | `None` |

An API using only scalars, strings and collections requires no NumPy dependency.
A single vector or tensor parameter or result enables NumPy for the package.

## Scalars and strings

Integer inputs must implement Python's integer index protocol and fit the
specified width. For example, `3.0` fails for `int` even though its value is
integral. Conversion never wraps an out-of-range integer.

| C# type | Python result | Numeric element dtype |
| --- | --- | --- |
| `sbyte`, `byte` | `int` | `int8`, `uint8` |
| `short`, `ushort` | `int` | `int16`, `uint16` |
| `int`, `uint` | `int` | `int32`, `uint32` |
| `long`, `ulong` | `int` | `int64`, `uint64` |
| `float`, `double` | `float` | `float32`, `float64` |
| `bool` | `bool` | Unsupported for vectors and tensors |
| `string` | `str` | Unsupported for vectors and tensors |

Floating-point inputs accept real values convertible with `float()`. Strings,
bytes and complex numbers are rejected. Finite values outside the target range
raise `OverflowError`. Normal rounding applies, and NaN and infinities are
allowed. A Boolean accepts only integer-like `0` or `1`, including `False` and
`True`. Text requires a Python `str` and uses strict UTF-8. Embedded null
characters survive a round trip.

## Collections

Collections are copied in both directions. The input annotation describes a
Python protocol. The result is a concrete built-in container, even for an
interface such as `IEnumerable<T>`. SharpBind consumes lazy results before
returning to Python.

| Kind | Python input | Python result | Supported C# declarations |
| --- | --- | --- | --- |
| Sequence | `Iterable[T]` | `list[T]` | `List<T>`, `IList<T>`, `IReadOnlyList<T>`, `ICollection<T>`, `IReadOnlyCollection<T>`, `IEnumerable<T>` |
| Ordered container | `Iterable[T]` | `list[T]` | `Queue<T>`, `Stack<T>`, `LinkedList<T>`, `Collection<T>`, `ReadOnlyCollection<T>` |
| Set | `Iterable[T]` | `set[T]` | `HashSet<T>`, `SortedSet<T>`, `ISet<T>`, `IReadOnlySet<T>` |
| Dictionary | `Mapping[K, V]` | `dict[K, V]` | `Dictionary<K, V>`, `IDictionary<K, V>`, `IReadOnlyDictionary<K, V>`, `SortedDictionary<K, V>`, `SortedList<K, V>`, `ReadOnlyDictionary<K, V>` |

The collection wrappers `Collection`, `ReadOnlyCollection` and
`ReadOnlyDictionary` live in `System.Collections.ObjectModel`. The other
declarations are in `System.Collections.Generic`.

Sequence and set inputs exclude `str`, `bytes`, `bytearray` and mappings.
A dictionary requires a mapping, so a list of pairs must first be converted
to a `dict`. The same rules apply at every nesting level.

- Sequence items and dictionary values may be scalars, strings or supported
  collections. Arrays, tensors and arbitrary objects cannot be nested.
- Keys and set items must be scalars or strings so Python can hash them.
  Dictionary keys must be non-null. A `HashSet<string?>` can contain `None`.
- Lists and dictionaries follow managed enumeration order. The first Python
  item is the next item dequeued from a queue or popped from a stack. A
  sorted dictionary returns entries in its managed sort order.
- Sets remove duplicates and have no guaranteed Python iteration order.
  Managed input containers use their default comparers. Object identity and
  custom comparers do not cross the boundary.

For example, `Dictionary<string, List<int>?>?` accepts
`Mapping[str, Iterable[int] | None] | None` and returns
`dict[str, list[int] | None] | None`. A tuple is valid as an input value,
and the corresponding result is a list. See [using collections in Python](python-runtime.md#pass-collections).

## Numeric arrays and tensors

`T` must be one of the ten numeric element types in the scalar table. A
`T[]` accepts one-dimensional array-like input. Strided vectors can be copied,
and differing dtypes undergo checked element conversion. Both the managed
input and the returned NumPy array have independent storage. Vectors and
encoded collection buffers are subject to .NET array length limits.

Tensor inputs accept NumPy arrays, compatible numeric buffers and CPU DLPack
producers. Storage must be aligned and match the native dtype exactly.
A tensor preserves shape and signed byte strides. Rank ranges from 0 to 32.
A scalar of rank zero has one element, while any zero dimension gives an
empty tensor. Dimensions and strides use signed 64-bit integers with checked
size and offset arithmetic.

| Declaration | Access | Lifetime |
| --- | --- | --- |
| `ReadOnlyTensorView<T>` | Read strided, transposed or reversed data | Borrowed for the call |
| `TensorView<T>` | Write to writable, C-contiguous data | Borrowed for the call |
| `Tensor<T>` input | Read strided data, write only to writable C-contiguous data | The binding disposes the input handle at call exit. Use `Retain()` to keep another handle. |
| `[WritableTensor] Tensor<T>` input | Requires writable C-contiguous data at binding entry | Same retention and disposal rules as `Tensor<T>` |
| `Tensor<T>` result | The returned array reflects the storage's access flags | Ownership of the returned handle transfers to Python. Views keep storage alive. |

See [tensor ownership in C#](tensors.md) for retention, memory access and
returning arrays, or [sharing arrays in Python](python-runtime.md#share-an-array-for-in-place-changes)
for preparing input storage.

## Nullability and defaults

`None` represents an allowed null reference. It is distinct from an empty
string, vector or collection. A nullable parameter is still required unless
the C# declaration supplies a default.

SharpBind reads the input contract of parameters, including `[AllowNull]` and
`[DisallowNull]`, and the output contract of return values. An unannotated
reference in a nullable-oblivious assembly permits null, except for dictionary
keys and tensor owners. Nullable value types such as `int?` are unsupported.

## Unsupported signatures

Export synchronous, Native AOT-compatible methods. Use a C# facade to adapt
properties, events, callbacks, asynchronous methods, generic methods and
by-reference or `params` parameters. Generic classes require
[named specializations](exporting-apis.md#specialize-a-generic-class).

Enums, `char`, `decimal`, complex values, custom structs, nongeneric collections
and arbitrary object parameters or results have no binding. Use a CPU tensor
for rectangular numeric data, or nested lists for variable-length rows.
Multidimensional and jagged C# arrays and GPU tensors are unsupported.
