# PYTHON_DISTRIBUTION

This package provides Python bindings for NativeBindings. The wheel includes
the native library, Python wrappers and type stubs. You can install it on a
compatible host without a .NET installation or compiler.

```shell
python -m pip install PYTHON_DISTRIBUTION
```

Import `PYTHON_MODULE` in Python. Use `help()` on an exported class or method
to inspect its signature and documentation. Use a `with` block for instances
or call `close()` when finished. Lists, sets and dictionaries are copies.
Numeric array methods can share storage, so check the method's documentation
before modifying an array. NumPy is installed automatically for array and
tensor APIs.

## Build a wheel from source

Build on the target OS and architecture. Install the .NET 9 or later SDK,
Native AOT build tools, a C compiler and conventional 64-bit CPython 3.11
or later with development headers. From the directory containing
`pyproject.toml`, install the build tools and create a local wheel.

```shell
python -m pip install "hatchling>=1.27,<2" "twine>=6" "setuptools>=77"
dotnet msbuild native/NativeBindings.csproj -restore -t:SharpBindPackage -p:Configuration=Release -p:SharpBindLocalWheel=true
```

The wheel appears in `dist/`. Set `SharpBindPythonExecutable` to select an
interpreter or `SharpBindWheelOutput` to change the destination. Use the
MSBuild target for native compilation and packaging. Direct `python -m build`,
editable installs and source distributions are unsupported.

For a release, omit `-p:SharpBindLocalWheel=true`. Linux x64 releases require a
`manylinux_2_28` environment, `auditwheel>=6` and `patchelf>=0.14`. Apple
Silicon macOS 14+ releases require `delocate>=0.12`. Windows x64 needs no
additional repair tool. See [SharpBind wheel builds](https://skaipi.github.io/SharpBind/configuration.html#wheel-builds).
