# SharpBind

<div class="sharpbind-wordmark">
  <img class="sharpbind-logo-light" src="images/SharpBind_full_logo.svg" alt="SharpBind — C# bindings for Python" width="2048" height="682">
  <img class="sharpbind-logo-dark" src="images/SharpBind_full_logo_dark.svg" alt="" width="2048" height="682" aria-hidden="true">
</div>

SharpBind packages a C# library as a Python wheel. You select public classes
and methods with `[PythonExport]`. A binding project compiles them into a
self-contained native library and packages it with generated Python wrappers,
docstrings, type stubs and private runtime support. Installing a compatible
wheel requires no .NET runtime.

## Build a package

[Build your first wheel](getting-started.md) to expose a stateful C# class
and update a NumPy array in place. For an existing library, start with
[designing the exported API](exporting-apis.md).

The most important design choice is how long the two languages need access
to the same data. A collection or numeric vector gives each side an independent
copy. A tensor view shares storage for one call. A tensor owner can keep it
alive across calls. Compare [supported types](supported-types.md) and
[how to manage shared storage in C#](tensors.md).

For exact settings, see the [export attribute](reference/python-export-attribute.md)
and [build configuration](configuration.md) references.

## Use a package from Python

[Using generated Python APIs](python-runtime.md) explains how to pass
containers, prepare arrays for in-place operations, close instances and
interpret exceptions.

## Work on SharpBind

Read the [architecture overview](architecture.md) to see how generated code
and shared runtime code fit together. Use the [contributor guide](contributing.md)
to test a change, and consult [ABI maintenance](abi-maintenance.md) and
[collection codecs](collection-codecs.md) when changing how data crosses
the native boundary.
