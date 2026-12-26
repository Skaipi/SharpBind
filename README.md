<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="https://raw.githubusercontent.com/Skaipi/SharpBind/HEAD/docs/images/SharpBind_full_logo_dark.svg">
    <img src="https://raw.githubusercontent.com/Skaipi/SharpBind/HEAD/docs/images/SharpBind_full_logo.png" alt="SharpBind — C# bindings for Python" width="600">
  </picture>
</p>

# SharpBind

SharpBind turns a C# library into a Python wheel. Mark the public methods you
want to expose with `[PythonExport]`. SharpBind generates Python classes,
signatures, docstrings and type stubs, then compiles the C# code into a
self-contained native library with .NET Native AOT.

Python users install the wheel with `pip`. Each wheel includes its own binding
support, so users need no .NET installation or separate SharpBind package.
APIs with numeric arrays or tensors declare NumPy as a dependency.

[Build your first wheel](https://skaipi.github.io/SharpBind/getting-started.html) · [Documentation](https://skaipi.github.io/SharpBind/) · [Supported types](https://skaipi.github.io/SharpBind/supported-types.html)

## Share a NumPy array with C#

The method signature controls how data moves between languages. A writable
`TensorView<double>` lets C# update the caller's array in place. The exported
class can also hold state between calls.

```csharp
using SharpBind;

[PythonExport]
public sealed class Scaler
{
    private readonly double factor;

    [PythonExport]
    public Scaler(double factor) => this.factor = factor;

    [PythonExport]
    public void ScaleInPlace(TensorView<double> values)
    {
        for (long i = 0; i < values.Length; i++)
            values[i] *= factor;
    }
}
```

With the generated package installed as `example_lib`, Python can pass a
writable, C-contiguous `float64` array directly.

```python
import numpy as np
from example_lib import Scaler

values = np.arange(4, dtype=np.float64)
with Scaler(factor=2.0) as scaler:
    scaler.scale_in_place(values=values)

np.testing.assert_array_equal(values, [0, 2, 4, 6])
```

The view expires when the method returns. Leaving the `with` block releases the
managed instance. The array still belongs to Python.

## Choose a data contract

| What the method needs | C# signature |
| --- | --- |
| Independent values, including nested Python containers | Scalars, strings, lists, sets or dictionaries |
| An independent one-dimensional numeric array | `T[]` |
| Read access to a slice, transpose or reversed array | `ReadOnlyTensorView<T>` |
| In-place updates to contiguous storage | `TensorView<T>` |
| A shared array result or storage retained across calls | `Tensor<T>` |
| Retained input that must support in-place updates | `[WritableTensor] Tensor<T>` |


SharpBind supports synchronous static methods, stateful classes and named
specializations of generic classes. Exported code must be Native AOT-compatible.
Use a C# facade for APIs that depend on async methods, callbacks or arbitrary
object graphs. Shared tensors require CPU storage.

## Build and distribute a package

Library authors need the .NET 9 or later SDK, Native AOT build tools and
conventional 64-bit CPython. The [getting started guide](https://skaipi.github.io/SharpBind/getting-started.html)
shows how to scaffold a binding project, run the `SharpBindPackage` MSBuild
target and install the wheel.

Build a wheel on each target platform. Release targets are Windows x64, Linux
x64 with glibc 2.28 or later, and Apple Silicon macOS 14 or later. The test
matrix covers CPython 3.11–3.14. See [wheel builds](https://skaipi.github.io/SharpBind/configuration.html#wheel-builds)
for prerequisites and release settings.

[Using generated packages](https://skaipi.github.io/SharpBind/python-runtime.html) · [Architecture](https://skaipi.github.io/SharpBind/architecture.html) · [Contributing](https://skaipi.github.io/SharpBind/contributing.html) · [Issues](https://github.com/Skaipi/SharpBind/issues) · [MIT license](https://github.com/Skaipi/SharpBind/blob/HEAD/LICENSE)

> Parts of the documentation, tests and build tools were created with AI assistance and may contain errors.
