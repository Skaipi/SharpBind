# Design an API for Python

Choose the operations Python callers need and expose them through public,
synchronous C# methods. If the existing library already has suitable
signatures, annotate those methods directly. Otherwise, add a small facade
that translates between the library's domain types and
[supported binding types](supported-types.md).

## Choose where state lives

A stateless operation can be an exported static method. Python calls it by
class name and has no instance to release. For example, a method that groups
measurements by station can return a dictionary of ordinary Python lists.

```csharp
using System.Collections.Generic;
using SharpBind;

/// <summary>Operations on measurements grouped by station.</summary>
public static class Measurements
{
    /// <summary>Put each station's readings in ascending order.</summary>
    /// <param name="byStation">A sequence of integer readings per station.</param>
    /// <returns>A new mapping with sorted readings.</returns>
    [PythonExport]
    public static Dictionary<string, List<int>> SortReadings(
        Dictionary<string, List<int>> byStation)
    {
        foreach (var readings in byStation.Values)
            readings.Sort();
        return byStation;
    }
}
```

The binding copies the input before calling C#. Sorting the managed lists
leaves the caller's lists unchanged. Returning the dictionary makes the new
order visible to Python.

```python
from example_lib import Measurements

source = {"north": [8, 3], "south": [5]}
result = Measurements.sort_readings(by_station=source)
assert result["north"] == [3, 8]
assert source["north"] == [8, 3]
```

When state must persist between calls, export the class, one public
constructor and each instance method. Python then owns a handle to one
managed object. If that object holds resources, implement `IDisposable` so
leaving a Python `with` block releases them. The
[counter example](getting-started.md#create-the-c-api) shows this class
structure.

Calls on the same instance are serialized by default. Set
`[PythonExport(ConcurrentCalls = true)]` on the class only when its state
can tolerate overlapping calls. Protect static state and shared array data
separately. See [threading and close](python-runtime.md#use-instances-from-multiple-threads).

## Choose how data moves

Use a collection when Python callers want built-in values, or a numeric
`T[]` when they want an independent one-dimensional NumPy result. Either
choice copies data. A method that modifies a copy must return the changed
value if Python needs to see it.

For large arrays or multidimensional data, a tensor view can avoid copying.
Declare a read-only view for strided reads and a writable view for in-place
operations. Use a [tensor owner](tensors.md) to return shared storage or
retain it after the call. Document dtype, layout and mutation requirements
where callers will find them in `help()`.

## Choose stable Python names

By default, `SortReadings(byStation)` becomes `sort_readings(by_station)`.
Renaming a C# parameter can therefore break Python keyword calls. Use a
facade with stable parameter names when the implementation changes often.

Give overloaded methods distinct Python names, for example
`[PythonExport(Name = "parse_text")]` and `[PythonExport(Name = "parse_bytes")]`.
The generator rejects duplicate names after conversion. The
[attribute reference](reference/python-export-attribute.md) lists naming,
default argument and declaration rules.

## Specialize a generic class

Python imports a separate class for each set of type arguments you choose.
Give each specialization a name and supply all its closed type arguments.
The generator validates each resulting constructor and method signature.

```csharp
using System.Numerics;
using SharpBind;

/// <summary>A running total with a fixed numeric type.</summary>
[PythonExport(typeof(int), Name = "IntegerAccumulator")]
[PythonExport(typeof(double), Name = "DoubleAccumulator")]
public sealed class Accumulator<T> where T : INumber<T>
{
    private T total;

    /// <summary>Start a new total.</summary>
    /// <param name="initial">The starting value.</param>
    [PythonExport]
    public Accumulator(T initial) => total = initial;

    /// <summary>Add a value and return the new total.</summary>
    /// <param name="amount">The value to add.</param>
    [PythonExport]
    public T Add(T amount) => total += amount;
}
```

```python
from example_lib import DoubleAccumulator, IntegerAccumulator

with IntegerAccumulator(10) as count, DoubleAccumulator(1.5) as weight:
    assert count.add(3) == 13
    assert weight.add(0.25) == 1.75
```

Here `IntegerAccumulator.add` checks a signed 32-bit integer and
`DoubleAccumulator.add` accepts a floating-point value. A generic method
cannot be exported directly. Wrap each needed specialization in a
nongeneric method.

## Publish documentation with the signature

Enable `GenerateDocumentationFile` in the managed library. Write XML
documentation on the exported declarations, including the containing class
of a static method. Use the C# parameter names in `<param>` and `<paramref>`.
The generator substitutes their Python names and includes summaries,
parameters, returns, remarks, exceptions and examples in docstrings.

A missing summary produces a warning by default. Set
`SharpBindStrictDocumentation` to `true` in the bridge project to fail the
build on missing summaries or parameter descriptions. `<inheritdoc/>` on
an exported declaration is rejected even when strict checking is off.
