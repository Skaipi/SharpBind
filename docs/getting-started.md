# Build your first wheel

Expose a C# counter as a Python class, build and install the `example-lib`
wheel, then add a method that updates a NumPy array in place. Start in an
empty directory and run all commands from there. The finished project has
two directories, `Example/` for your library and `python/` for the Python
package and its native binding project.

## Prerequisites

Use a [supported build host](configuration.md#wheel-builds) with the .NET 9
or later SDK, [Native AOT build tools](https://learn.microsoft.com/en-us/dotnet/core/deploying/native-aot/),
a C compiler and conventional 64-bit CPython 3.11–3.14 with development headers.
Activate a Python virtual environment so `python` selects the same interpreter
for the build and installation.

The commands below assume your NuGet sources provide SharpBind and its
matching project template. To use a checkout instead, follow
[building SharpBind locally](contributing.md#try-the-local-packages-in-a-new-project)
for the package and template installation steps.

```shell
python -m pip install "hatchling>=1.27,<2" "twine>=6" "setuptools>=77"
dotnet new classlib -n Example
dotnet add Example/Example.csproj package SharpBind
dotnet new install SharpBind
```

## Create the C# API

Replace the contents of `Example/Class1.cs` with the following code.
The class attribute opts the class into instance binding. Only the marked
constructor and method become part of the Python interface.

```csharp
using SharpBind;

/// <summary>A running integer total.</summary>
[PythonExport]
public sealed class Counter
{
    private int total;

    /// <summary>Start a counter.</summary>
    /// <param name="initial">The starting total.</param>
    [PythonExport]
    public Counter(int initial = 0) => total = initial;

    /// <summary>Add to the running total.</summary>
    /// <param name="amount">The amount to add.</param>
    /// <returns>The new total.</returns>
    [PythonExport]
    public int Add(int amount) => total += amount;
}
```

In `Example/Example.csproj`, add this property inside the existing
`<PropertyGroup>`. It makes the XML comments available to the generator
as Python docstrings.

```xml
<GenerateDocumentationFile>true</GenerateDocumentationFile>
```

## Build the Python package

Create the Python project and its **native bridge**, the .NET project that
compiles the exports into a shared library. The template interprets
`--library` relative to the generated `python/native/` directory. The two
`..` segments lead back to the working directory.

```shell
dotnet new sharpbind-python -n ExampleNative -o python --module example_lib --library ../../Example/Example.csproj
dotnet msbuild python/native/ExampleNative.csproj -restore -t:SharpBindPackage -p:Configuration=Release -p:SharpBindLocalWheel=true
python -m pip install --no-index --find-links python/dist example-lib
```

The build writes a local wheel to `python/dist/`. The distribution name for
`pip` is `example-lib`, and the import name is `example_lib`. The local build
skips platform repair. See [wheel builds](configuration.md#wheel-builds)
before publishing a package.

## Check the installed class

Run this code in Python. Both calls operate on the same managed counter.
The second call uses a keyword argument, and leaving the block releases the
instance.

```python
from example_lib import Counter

with Counter(10) as counter:
    assert counter.add(3) == 13
    assert counter.add(amount=2) == 15

assert counter.closed
help(Counter.add)
```

The assertions should pass and `help` should display the method description,
parameter and return value from the XML comments.

## Share a NumPy array

Add `Example/ArrayMath.cs`. A static method can opt in its containing class
on its own. The `TensorView<double>` parameter borrows the caller's storage
for the duration of the call.

```csharp
using SharpBind;

/// <summary>Operations on borrowed numeric storage.</summary>
public static class ArrayMath
{
    /// <summary>Increment every element in place.</summary>
    /// <param name="values">A writable, C-contiguous float64 array.</param>
    [PythonExport]
    public static void Increment(TensorView<double> values)
    {
        for (long i = 0; i < values.Length; i++)
            values[i] += 1;
    }
}
```

Rebuild after adding the export. This version of the wheel declares a NumPy
dependency. Install NumPy first so that `pip` can still install the local
wheel with the package index disabled. Force a reinstall because the example
keeps the same package version.

```shell
dotnet msbuild python/native/ExampleNative.csproj -restore -t:SharpBindPackage -p:Configuration=Release -p:SharpBindLocalWheel=true
python -m pip install "numpy>=1.26"
python -m pip install --no-index --find-links python/dist --force-reinstall --no-deps example-lib
```

Start a fresh Python process to load the rebuilt library.

```python
import numpy as np
from example_lib import ArrayMath

values = np.arange(4, dtype=np.float64)
ArrayMath.increment(values)
np.testing.assert_array_equal(values, [1, 2, 3, 4])
```

The change is visible through `values` because the method wrote directly
into the original array. For an independent copy, declare a `double[]`
parameter. For shared access beyond the call, see
[tensor ownership in C#](tensors.md).
