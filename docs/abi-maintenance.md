# Maintaining the binding schema and native ABI

A generated package depends on two agreements. The **schema** tells Python
which native entry point implements a method and how to interpret its
arguments and result. The **application binary interface (ABI)** defines how
those arguments occupy memory, who owns them and how a call reports failure.

The generator embeds the schema in the wrappers and writes a copy to
`bindings.json`. It generates function declarations in `bindings.h` and
implementations in `NativeExports.g.cs`. The common record layouts in C, C#
and Python are maintained by hand. Rebuild and ship the wrappers, private
support and native library together whenever the contract changes.

## Call and error conventions

Generated methods use `cdecl` and return a signed 32-bit status. An instance
method takes its `sb_handle` first. Explicit arguments follow in declaration
order, then caller-provided result slots for a non-void result, then an
`sb_error*`. Constructors write a handle. The status is `0` on success and
`-1` on failure.

Initialize the error record with `size = sizeof(sb_error)` and zero the
remaining fields. On failure, read the category and copy any UTF-8 diagnostic
text before releasing the record. A populated `lease` owns both strings.
Call `sharpbind_error_release` once for that lease, even if translating the
error fails. A subsequent call cannot invalidate an earlier error's text.

The integer category determines the Python exception and its `category`
attribute. When diagnostic text is available, `managed_type` gives the
original exception's full type name.

| Code | Managed failure | Python exception | Category |
| --- | --- | --- | --- |
| 1 | `ArgumentException` | `ValueError` | `argument` |
| 2 | `ObjectDisposedException` | `RuntimeError` | `closed` |
| 3 | `OverflowException` | `OverflowError` | `overflow` |
| 4 | `OutOfMemoryException` | `MemoryError` | `allocation` |
| 5 | `NotSupportedException` | `NotImplementedError` | `unsupported` |
| 6 | Other managed exception | `RuntimeError` | `managed` |
| Other | Unrecognized category | `RuntimeError` | `unknown` |

The native entry point initializes valid result slots before converting inputs.
On failure, do not interpret a result as a successful return. An input may
already have transferred ownership, and managed side effects can persist.
These rules matter when a later argument fails or a return value cannot be
encoded.

## Ownership across the boundary

| Value | Caller responsibility | Native responsibility |
| --- | --- | --- |
| Object handle | Use the creating provider and matching class release entry | Validate provider, token and type. Stop new calls and drain active calls before disposing. |
| Copied input | Keep the buffer alive through the call | Construct independent managed values |
| Copied result | Decode and call `sharpbind_free` on each non-null result buffer, even on conversion failure | Allocate and register the buffer with the returning provider |
| Borrowed tensor | Keep data and metadata alive throughout the call | Validate the descriptor and confine access to the call |
| Owned tensor input | Release any unconsumed token | Clear `lease` and `release` on successful adoption and dispose the call's handle on every exit |
| Tensor result | Adopt or release the transferred lease once | Transfer one live storage reference before disposing input handles |

An instance handle belongs to a provider, even if a different library issues
the same token number. A tensor lease instead carries its own release callback.
That callback must remain loaded, be safe to call from other threads and
never throw. See [the runtime architecture](architecture.md) for how Python
and managed code coordinate disposal.

## Copied buffers

An input is a pointer and a signed 64-bit length. A result uses output
pointers for both fields. The unit of the length and the representation
of null depend on the declared kind.

| Kind | Length unit | Nullable null |
| --- | --- | --- |
| String | UTF-8 bytes | Null pointer and length `-1` |
| Numeric vector | Elements of the declared numeric type | Null pointer and length `-1` |
| Collection | Bytes in the entire encoded value | Eight-byte payload containing the count `-1` |

An empty string or vector has length zero. A nonempty buffer requires a valid
pointer. Validate lengths against the managed array limit before constructing
a span or allocating output storage.

## Copied collection buffers

One collection occupies one allocation, including all nested values.
The C signature uses `const uint8_t*` and `int64_t` for an input and
`uint8_t**` and `int64_t*` for a result. The schema kinds `list`, `set` and
`dictionary` all carry an `item` description. A dictionary also has a `key`.
Each description specifies its own nullability.

All counts and string byte lengths **inside the payload** are signed
little-endian 64-bit integers. A header of `-1` ends an allowed null value
immediately. A header of `0` denotes a present, empty value. No other negative
header is valid.

| Value | Layout |
| --- | --- |
| Scalar | Fixed ABI width in native byte order. A Boolean is one byte, `0` or `1`. |
| String | Byte length followed by exactly that many strict UTF-8 bytes |
| List or set | Item count followed by that many encoded items |
| Dictionary | Entry count, then all keys, then all values. Both blocks use that same count. |

For a `Dictionary<string, List<int>?>` containing `{"x": [1, 2], "y": None}`,
the payload is 50 bytes. Offsets below are in bytes from its start.

| Offset | Contents | Interpretation |
| --- | --- | --- |
| 0 | `2` | Two entries |
| 8 | `1`, then `x` | First key, 9 bytes |
| 17 | `1`, then `y` | Second key, 9 bytes |
| 26 | `2`, then two 32-bit integers `1` and `2` | First list, 16 bytes |
| 42 | `-1` | Second list is null |

Validate each block against the **remaining** bytes, including the space
already consumed by variable-width keys. Reject impossible counts before
allocating a container, and reject truncated data, invalid Boolean bytes,
invalid UTF-8 and trailing bytes. Dictionary reconstruction must detect
duplicate keys under the receiving language's equality rules.

The managed reader must finish one whole input before the exported method
runs. Python must release all temporary views, including views reachable
through a traceback, before freeing a native result. See
[collection codecs](collection-codecs.md) for composition, construction
and the consequences of changing this layout.

## Tensor descriptors

Set `sb_tensor.size` to `sizeof(sb_tensor)`. The only supported device is
CPU type `1`, device ID `0`. Flag bit 0 grants write access. Other flag bits
are invalid. Shape entries are nonnegative lengths, and strides are signed
byte distances. Each stride must be a multiple of the element size and
cannot be `INT64_MIN`. Rank zero describes one element. Ranks 1 through 32
require both shape and strides.

The data pointer addresses logical element zero. A reversed view can reach
bytes before that address. Validate alignment, element counts, byte lengths
and the lowest and highest reachable addresses with checked arithmetic.
A zero dimension makes the tensor empty, even if multiplying earlier
dimensions alone would overflow. An empty tensor needs no data pointer.
The exporter remains responsible for a live allocation covering every
reachable element.

A writable view and a `[WritableTensor]` owner parameter both require
writable C-contiguous storage. The latter combines schema access `writable`
with lifetime `retainable`. Validate before consuming the lease.
For nonempty tensors, a singleton axis places no restriction on the stride beyond the
general stride checks. Read access can use negative or zero strides. Keep
the C adapter and managed validation consistent on these cases.

When adopting an owned tensor, copy the shape and strides before the caller
can release those metadata buffers. Share the element storage through the
lease. Clearing the caller's ownership fields signals that the receiver
has taken responsibility for exactly one release.

## Changing the schema version

Change `BindingSchema.SchemaVersion` in the generator and `SCHEMA_VERSION` in
the private Python runtime's `_abi.py` together for incompatible changes to
the schema, calling convention, layouts, dtype IDs or ownership rules.
Compatible internal refactoring needs no version change.

Python checks the embedded schema version before loading the library.
There is no independent ABI handshake with the binary. Mixing old and new
artifacts can therefore pass the schema check and still call an incompatible
function.

## Where to make a change

The C declarations in `python/common-runtime/native/abi.h` are embedded in
the generated header. Edit this source and keep field order, widths, alignment
and ownership consistent with the following declarations.

| C record | C# in `SharpBind.Interop` | Python in `_abi.py` |
| --- | --- | --- |
| `sb_handle` | `SbHandle` in `AbiTypes.cs` | `Handle` |
| `sb_error` | `SbError` in `AbiTypes.cs` | `Error` |
| `sb_tensor` | `TensorDescriptor` | `Descriptor` |

For changes beyond record layout, review the parts that produce and consume
the affected data together.

| Change | Components that must agree |
| --- | --- |
| Call shape or schema | Generator type mappings, `BindingSchema`, native and Python emitters, C declarations, Python ctypes signatures, argument and result conversion |
| Primitive type | `TypeMapping`, `LogicalElement`, Python annotations, scalar bounds in `_conversion.py` and collection formats in `_collections.py` |
| Tensor dtype | Managed `TensorElement`, native `dtypes.h`, Python `TENSOR_DTYPES`, descriptor validation, buffer formats and DLPack codes |
| Tensor rank or ownership | `TensorDescriptorValidation`, `TensorMemory`, `TensorInterop` and the C adapter's descriptor and lease handling |
| Host platform | `build/python/sharpbind_pack/_platform.py`, native staging, library validation, wheel repair and the CI matrix |

Preserve assigned tensor dtype IDs when adding an element type. A Boolean
scalar has an ABI representation but no tensor dtype. The packager bundles
the same platform check used during the build so installed packages can
reject incompatible hosts.

## Verifying a change

Run the [managed and installed-wheel checks](contributing.md#build-and-test)
against fresh outputs. Compare structure sizes and field offsets across
managed, C and ctypes declarations. For a representation change, test known
bytes in both directions. For an ownership change, exercise successful
transfer, rejection before adoption, failure after adoption and cleanup
while a Python exception remains reachable.
