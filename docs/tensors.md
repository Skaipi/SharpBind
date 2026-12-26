# Tensor ownership in C#

Use a tensor to share numeric CPU storage with Python. The element type fixes
the dtype. The choice between a view and an owner determines how long C# may
access the data. A reference can keep the storage alive without protecting
its contents from changes through another reference.

| Requirement | C# type | Who ends access? |
| --- | --- | --- |
| Read during a call, including strided input | `ReadOnlyTensorView<T>` | The call ends the borrow |
| Update contiguous elements in place | `TensorView<T>` | The call ends the borrow |
| Keep a reference beyond a call | `Tensor<T>` parameter | The binding disposes the parameter. Your code disposes each retained handle. |
| Require writable contiguous input and keep it across calls | `[WritableTensor] Tensor<T>` parameter | Same ownership rules as `Tensor<T>` |
| Return shared storage | `Tensor<T>` result | Python takes the returned handle's storage reference |

If the method needs its own copy of a one-dimensional input, use `T[]`.
See [numeric arrays and tensors](supported-types.md#numeric-arrays-and-tensors)
for supported dtypes, dimensions and layouts.

## Borrow storage for one call

A view is a `ref struct` over validated storage. Its indexer uses flattened,
row-major **logical** order. For a reversed or transposed input the read-only
view follows the signed byte strides, so adjacent logical elements can occupy
nonadjacent addresses. A writable view requires writable C-contiguous storage.

Use `AsSpan()` to call an existing span algorithm only when the storage is
contiguous and the element count fits in `int.MaxValue`. A read-only view
can accept a strided input that `AsSpan()` subsequently rejects. Keep the
view, spans and any pointers derived from them within the call. The
[in-place increment example](getting-started.md#share-a-numpy-array) uses
the indexer directly.

## Retain tensor inputs in managed objects

A `Tensor<T>` parameter is a temporary handle. The binding disposes it when
the call ends, including when the method throws. Assigning that handle to a
field leaves the field referring to a disposed handle. Call `Retain()` to
acquire an independent reference to the same storage.

For example, add this class to the [example library](getting-started.md)
and rebuild the wheel. The dataset owns the reference it acquires in the
constructor and releases it in `Dispose()`.

```csharp
using System;
using SharpBind;

/// <summary>A dataset that shares the caller's storage.</summary>
[PythonExport(ConcurrentCalls = true)]
public sealed class Dataset : IDisposable
{
    private readonly Tensor<double> values;

    /// <summary>Keep a reference to the input until the dataset closes.</summary>
    /// <param name="input">A float64 CPU array, possibly strided.</param>
    [PythonExport]
    public Dataset(Tensor<double> input) => values = input.Retain();

    /// <summary>Sum the current values in logical order.</summary>
    [PythonExport]
    public double Sum()
    {
        double total = 0;
        for (long i = 0; i < values.Length; i++)
            total += values[i];
        return total;
    }

    /// <summary>Release the dataset's storage reference.</summary>
    public void Dispose() => values.Dispose();
}
```

```python
import numpy as np
from example_lib import Dataset

values = np.arange(4, dtype=np.float64)
with Dataset(values) as dataset:
    values[0] = 10
    assert dataset.sum() == 16
    del values
    assert dataset.sum() == 16
```

The first assertion shows that both languages see the same data. The second
shows that the dataset keeps the exporter alive after the Python name goes
away. Leaving the block releases the dataset's reference. Avoid resizing or
concurrently modifying the storage while any user still relies on it.

## Read, write, and borrow memory

Once a `Read(...)` or `Write(...)` callback starts, disposal of the original
handle cannot invalidate the callback's view. If the handle closes first,
acquisition throws `ObjectDisposedException`. The view and any spans derived
from it expire at callback exit. Callbacks can run concurrently and give no
exclusive access to the data.

For example, to allow a managed caller to dispose `values` while a scan is
running, implement `Sum` with a single callback around the loop.

```csharp
public double Sum() => values.Read(static view =>
{
    double total = 0;
    for (long i = 0; i < view.Length; i++) total += view[i];
    return total;
});
```

`tensor.Memory` provides a sliceable `ReadOnlyMemory<T>` for contiguous
storage of at most `int.MaxValue` elements. It borrows from that specific
handle. Finish all work, including worker tasks, before disposing or
transferring the handle. To extend access, retain a handle first and obtain
`Memory` from that handle. A live `Memory.Pin()` holds an independent
reference until the pin is disposed.

Disposal is idempotent. Once a handle is disposed or transferred, element
access and `Retain()` fail. Previously obtained spans must no longer be used.
Metadata such as `Length`, `Shape`, `Strides`, `IsReadOnly` and
`IsContiguous` remains available.

## Create and return tensors

`Tensor<T>.Allocate(shape)` creates zero-filled, writable native storage.
`Tensor<T>.FromArray(values, readOnly: true)` copies a managed vector into
independent read-only storage. Omitting `readOnly` makes the copy writable.

Returning a tensor transfers that handle's reference to Python. The binding
transfers the result before disposing temporary inputs, so returning the input
itself is valid. These methods can be added inside `ArrayMath`.

```csharp
/// <summary>Return a new writable vector.</summary>
[PythonExport]
public static Tensor<double> Create() => Tensor<double>.FromArray([1, 2, 3]);

/// <summary>Share the input storage with the returned array.</summary>
/// <param name="input">A float64 CPU array.</param>
[PythonExport]
public static Tensor<double> Echo(Tensor<double> input) => input;
```

If a field must remain usable after the method returns, return
`field.Retain()`. Returning the field itself would transfer its handle.
Python receives a [NumPy array](python-runtime.md#work-with-returned-arrays)
whose views keep the storage alive.

## Release retained Python storage

Releasing the last managed reference to an imported tensor can require
Python cleanup. The adapter queues releases from worker and finalizer threads
and performs Python cleanup with the GIL held. Generated calls drain pending
releases. A .NET finalizer never waits for Python to release the GIL.

Dispose retained objects before interpreter shutdown. Late finalizers cannot
safely call back into a stopped interpreter.
