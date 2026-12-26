# Using generated Python APIs

Import the package built for your library. Each wheel bundles its native code
and private SharpBind support. You can use the generated classes without
installing .NET or importing SharpBind. Packages with numeric vector or
tensor APIs also depend on NumPy.

Generated methods have Python signatures, keyword arguments, defaults and
type stubs. Use `help(Counter.add)` or your editor to inspect a method.
Check the method documentation for numeric widths, layout restrictions and
whether it modifies input arrays.

The examples use the `example_lib` package from
[Build your first wheel](getting-started.md). Examples that use additional
exports link to their C# declarations.

## Create and close an instance

A Python instance keeps a managed object alive between calls. Use a `with`
block to release it when you finish, including when a call raises an exception.

```python
from example_lib import Counter

with Counter(initial=10) as counter:
    assert counter.add(amount=3) == 13
    assert counter.add(2) == 15

assert counter.closed
```

You can also call `close()` explicitly in a `finally` block. Closing releases
the instance and invokes its managed `Dispose()` method if it implements
`IDisposable`. Repeated closes are safe. Calling an instance method after
closing raises `RuntimeError`. Managed instances cannot be copied, deep-copied
or pickled.

Static methods such as `ArrayMath.increment` have no instance to close.

## Pass Python values

Python annotations describe the value category. The C# declaration determines
the range. For example, a parameter annotated as `int` can represent a
32-bit signed integer, whose maximum value is `2**31 - 1`.

| Expected value | Accepted input | Example rejection |
| --- | --- | --- |
| Integer | `int` or an object implementing `__index__`, including NumPy integers | `3.0` raises `TypeError`. An out-of-range integer raises `OverflowError`. |
| Floating-point number | Real values convertible with `float()`, including NaN and infinity | Strings, bytes and complex values raise `TypeError`. Finite overflow raises `OverflowError`. |
| Boolean | `True`, `False` or an integer-like `0` or `1` | `2` raises `ValueError` and `"yes"` raises `TypeError`. |
| Text | `str`, encoded as strict UTF-8 | Bytes require explicit decoding first. |

Pass `None` only when the signature permits it. A nullable argument can still
be required. An empty string, array or collection is a present value.

## Pass collections

A generated method accepts iterables for sequences and sets, and mappings
for dictionaries. This applies recursively. For example, the
[measurement API](exporting-apis.md#choose-where-state-lives) accepts a
tuple or iterator for each station's readings. Its result is a dictionary
of lists.

```python
from example_lib import Measurements

samples = iter([8, 3])
result = Measurements.sort_readings({"north": samples, "south": (5,)})
assert result == {"north": [3, 8], "south": [5]}
assert list(samples) == []
```

Conversion consumes iterators before the managed method starts. Containers
are snapshots in both directions. Changes made to a managed list do not
alter the original Python list, and you can modify returned containers
independently.

A string, `bytes`, `bytearray` or mapping cannot stand in for a sequence or
set. Pass a mapping for a dictionary, even if a list of pairs contains the
same information. The [collection reference](supported-types.md#collections)
covers ordering, hashability and nullability.

## Choose between copied and shared arrays

Two methods can both accept a NumPy array and have very different effects.
Use the C# type or the library's documentation to identify the contract.

| Parameter | What the method receives | Consequence for Python |
| --- | --- | --- |
| `T[]` | A copy of one numeric vector | Your source is independent of changes in C#. |
| `ReadOnlyTensorView<T>` | Read access to your storage during the call | Slices, transposes and reversed arrays are supported. |
| `TensorView<T>` | Write access during the call | Updates affect the original writable C-contiguous array. |
| `Tensor<T>` | A storage handle the method may retain | The library can keep the storage alive after the call. |
| `[WritableTensor] Tensor<T>` | A retainable handle to writable C-contiguous storage | In-place changes can continue after the call. |

### Pass a copied vector

A copied vector can come from a list or a one-dimensional array, including a
strided array. Differing dtypes undergo checked conversion. For example, an
`int[]` parameter rejects `[1.5]`. Passing a matrix to a vector parameter raises
`ValueError`. A returned `T[]` is an independent one-dimensional NumPy array.

### Share an array for in-place changes

A tensor parameter needs existing, aligned CPU storage with the exact native
dtype. A Python list has no such storage. The tutorial's `ArrayMath.increment`
requires writable, C-contiguous `float64` elements. C-contiguous means that
elements are laid out in row-major order.

```python
import numpy as np
from example_lib import ArrayMath

source = np.arange(6, dtype=np.float64)
every_other = source[::2]
values = np.ascontiguousarray(every_other)
ArrayMath.increment(values)

np.testing.assert_array_equal(values, [1, 3, 5])
np.testing.assert_array_equal(source, [0, 1, 2, 3, 4, 5])
```

The slice skips elements. Making it contiguous created a new array, so
the update is visible through `values` alone. To modify the original array
directly, pass `source` to the method.

| Problem | How to prepare the input |
| --- | --- |
| Wrong dtype | Use `np.asarray(values, dtype=np.float64)` for a C# `double` parameter. |
| Strided layout for a write | Use `np.ascontiguousarray(values)`. |
| Read-only or unaligned storage | Make an aligned writable copy with `values.copy(order="C")` for a NumPy array. |

Preparing storage can allocate a copy. Keep the array you actually pass.
Keep the allocation and layout stable. Coordinate overlapping reads and
writes across all aliases. A read-only view limits
what the method can do through that view.
Another reference may still change the same bytes.

## Work with returned arrays

A `Tensor<T>` result becomes an ordinary NumPy array sharing the returned
storage. Its `shape`, `strides`, `dtype` and `flags.writeable` describe that
storage. Use `copy()` when you need an independent array.

For example, the [tensor result methods](tensors.md#create-and-return-tensors)
include an `echo` method that returns its input storage. Keeping a slice of the
result is enough to keep that storage alive.

```python
import numpy as np
from example_lib import ArrayMath

source = np.arange(4, dtype=np.float64)
result = ArrayMath.echo(source)
assert np.shares_memory(result, source)
view = result[::2]
del result, source
np.testing.assert_array_equal(view, [0, 2])
```

The array's private owner keeps the storage and its native provider alive.
No array `close()` call is needed. A retained managed handle can extend
the lifetime further. Read-only storage produces a read-only array.

### Exchange storage with DLPack

Pass a CPU producer implementing `__dlpack__` and `__dlpack_device__` directly
to a tensor parameter. SharpBind supports legacy and versioned DLPack, as
well as compatible numeric buffers. GPU devices and tensor imports requiring
an implicit copy are unsupported.

Returned NumPy arrays expose NumPy's own DLPack interface. A compatible
consumer holds its own reference to the storage. This lets two generated
packages exchange arrays while keeping their private runtimes independent.

## Handle errors

A failed input conversion prevents the target C# method from running. Once
the method has started, an exception can leave changes to instance state or
shared arrays visible.

| Python exception | Common cause |
| --- | --- |
| `TypeError` | Unsupported input type or a forbidden `None` |
| `ValueError` | Wrong shape, invalid Boolean value or managed argument error |
| `OverflowError` | Numeric range or size limit exceeded, or managed arithmetic overflow |
| `BufferError` | Storage cannot be shared with the requested dtype, layout, access or device |
| `RuntimeError` | Closed instance, reentry, incompatible binding or other managed failure |
| `MemoryError` | Allocation failure |
| `NotImplementedError` | Unsupported host or native capability |

Errors translated from managed code also expose `category` and `managed_type`.
For example, an unhandled `System.InvalidOperationException` maps to a
`RuntimeError` with category `"managed"`. For diagnostics, use
`getattr(error, "managed_type", None)` since Python conversion errors may
lack these attributes.

## Use instances from multiple threads

Native calls on one instance run one at a time by default. A library may
explicitly allow overlap. Static methods and distinct instances have no
shared instance lock. Coordinate access to shared arrays separately.

When another thread starts closing an instance, `closed` becomes true and
new calls are rejected. Closing waits for active calls to finish. Reentering
the same instance or closing it from the thread already executing its
native call or disposal raises `RuntimeError`. This prevents a thread from
waiting on itself.

### Custom argument objects

Argument conversion runs before the instance is reserved for a native call.
A custom `__index__`, iterator or `__dlpack__` hook can therefore call another
method on that instance. If the hook closes the instance, the pending call
checks the state again and fails before entering its C# method.

```python
from example_lib import Counter

with Counter() as counter:
    class ClosingValue:
        def __index__(self):
            counter.close()
            return 1

    try:
        counter.add(ClosingValue())
    except RuntimeError:
        assert counter.closed
    else:
        raise AssertionError("The closed counter accepted a call")
```

<a id="access-imported-tensor-storage-from-c"></a>
<a id="retain-tensor-inputs-in-managed-objects"></a>
<a id="read-write-and-borrow-memory"></a>
<a id="create-and-return-tensors"></a>
<a id="release-retained-python-storage"></a>

## Implementing the C# side

Library authors can find the rules for [retaining an input](tensors.md#retain-tensor-inputs-in-managed-objects),
[borrowing memory](tensors.md#read-write-and-borrow-memory) and
[returning shared arrays](tensors.md#create-and-return-tensors) in the
tensor ownership guide.
