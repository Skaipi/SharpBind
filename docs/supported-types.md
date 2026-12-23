# Supported types

| C# type | Python value | Policy |
| --- | --- | --- |
| Signed/unsigned 8/16/32/64-bit integer | int | Checked |
| float / double | float | Finite overflow rejected; NaN/infinity supported |
| bool | bool | Integer-indexable input equal to 0 or 1 |
| string / string? | str / str or None | Strict UTF-8 copy |
| Numeric T[] / T[]? | 1D array-like input; NumPy result | Checked copy |
| List<T>, sequence interfaces and wrappers | list | Copied buffer; enumeration order preserved |
| Dictionary<TKey, TValue>, dictionary interfaces and wrappers | dict | Copied key/value buffers |
| HashSet<T>, SortedSet<T>, ISet<T>, IReadOnlySet<T> | set | Copied buffer; default managed comparer for inputs |
| ReadOnlyTensorView<T> input | NumPy array, CPU DLPack producer or numeric buffer | Borrow exact CPU dtype; signed byte strides |
| TensorView<T> input | Writable NumPy array, CPU DLPack producer or numeric buffer | Borrow exact dtype; C-contiguous |
| Tensor<T> input | NumPy array, CPU DLPack producer or numeric buffer | Call-owned managed handle; Retain() explicitly extends storage lifetime |
| Tensor<T> result | NumPy ndarray | Shares native storage; arrays and views keep it alive |
| void | None | Synchronous call |

Array and tensor elements are numeric integer/floating-point primitives.
Collection elements support all scalar types above, including bool, strings and nested collections.
Dictionary keys and set elements must be scalars or strings, so they have hashable Python equivalents.
Dictionary keys must be non-null. Nullable collections and nullable reference elements respect their annotations.
Boolean arrays, enums, char, decimal, complex and custom structs are unsupported.

Supported sequence declarations are `List<T>`, `IList<T>`, `IReadOnlyList<T>`,
`ICollection<T>`, `IReadOnlyCollection<T>`, `IEnumerable<T>`, `Queue<T>`, `Stack<T>`,
`LinkedList<T>`, `Collection<T>` and `ReadOnlyCollection<T>`.
Queues use dequeue order and stacks use pop order, with the first Python item at the front or top.
Dictionary declarations include `Dictionary<TKey, TValue>`, `IDictionary<TKey, TValue>`,
`IReadOnlyDictionary<TKey, TValue>`, `SortedDictionary<TKey, TValue>`,
`SortedList<TKey, TValue>` and `ReadOnlyDictionary<TKey, TValue>`.
The collection wrappers are in `System.Collections.ObjectModel`.
Sequence and set inputs accept iterables, excluding strings, bytes, bytearrays and mappings.
Dictionary inputs require a Python mapping. These input rules also apply to nested values.
Python annotations use `Iterable` and `Mapping` for inputs and the concrete built-ins for results.

Collections are snapshots in both directions. Numeric and Boolean elements travel in
contiguous primitive buffers; strings use strict UTF-8. Python results own their data,
and changes to either side do not affect the other side.
Managed enumeration order is preserved in lists and dictionaries; Python sets are unordered.
Custom comparers and container identity are not transferred, and managed input containers
use their default comparer. Lazy `IEnumerable<T>` results are materialized before returning.
Arrays and tensors inside collections, nongeneric collections and arbitrary object elements
are unsupported. Collection-only APIs do not require NumPy.

Nullable metadata is respected; oblivious reference metadata permits null.
Parameter checks use the input contract, including `[AllowNull]` and `[DisallowNull]`.
Return checks use the output contract.
Tensor owners are non-null, including when nullable metadata is absent.
`Tensor<T>.Allocate` and `FromArray` create native storage.
Borrowed views are ref structs: they cannot be returned or retained beyond a call.
Spans obtained from borrowed views share the same call lifetime.
The bindings construct views over validated foreign CPU storage.

Tensor lease inputs must be non-null.
The binding disposes the input handle when the call ends.
Call `Retain()` to obtain an independent handle for a field or other longer-lived owner, then dispose that handle when done.
`Read(...)` accepts strided layouts; `Write(...)` requires writable C-contiguous storage.
Both callbacks hold storage alive for their entire invocation.
See [retaining tensor inputs](python-runtime.md#retain-tensor-inputs-in-managed-objects).

Vectors and copied collection buffers retain .NET array limits.
Tensor rank is 0-32, dimensions/byte strides use signed 64-bit integers, and arithmetic is checked.
Rank-zero tensors contain one element.
An empty dimension produces an empty tensor.

Copied matrices/jagged arrays are unsupported; use tensor views or C# adaptation.
Open generic types, generic methods, GPU devices, callbacks across the Python boundary, async calls, properties/events, ref/out/params and object interchange are deferred.
