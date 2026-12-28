# How SharpBind connects C# and Python

SharpBind resolves the public API at build time. At runtime, Python needs
a description of each call and a native entry point that implements it.
Both come from the same validated C# declarations. This lets a wheel expose
ordinary Python signatures while Native AOT compiles calls to concrete
managed types.

## From an assembly to a wheel

The managed library defines the API. The bridge project builds that library
and gives the generator the assembly selected by .NET project-reference
resolution. Discovery reads export attributes, signatures, nullability and
XML documentation. It closes generic classes over the requested type
arguments and rejects unsupported signatures and naming conflicts before
writing generated files.

```mermaid
flowchart TD
    assembly["Annotated C# assembly"] --> model["Validated export model"]
    model --> wrappers["Wrappers with embedded schema and stubs"]
    model --> exports["C# entry points"]
    exports --> native["Native AOT library"]
    wrappers --> wheel["Platform wheel"]
    native --> wheel
    package["Python sources, runtime and adapter"] --> wheel
```

An exported method has a Python name, a native entry point and a type
description for each argument and result. The **logical type** describes what
the value means to the caller. The **binding type** adds the concrete managed
type and its representation at the native boundary. For example, a queue and
a stack can both produce a Python list, but the managed constructor must
respect the order in which each container removes items.

The generator produces Python wrappers and matching `.pyi` stubs. Each
wrapper module embeds a **schema**, the set of call descriptions used to
interpret arguments and results. The native side gets C# entry points that
call the managed library. Two additional build outputs describe this
interface for inspection and interoperability. `bindings.json` contains the
same schema, and `bindings.h` declares the native signatures for C callers.

The packager combines fresh generated outputs with handwritten Python
sources and a private copy of the runtime. It compiles the CPython adapter
and stages the native library and declared dependencies. Keeping generated
outputs separate from the source tree allows a rebuild to remove obsolete
exports without overwriting user-written Python code.

## One contract with two native implementations

With [CPU dispatch](configuration.md#automatic-cpu-dispatch)
enabled, the bridge generates and compiles the managed exports once. A
second publish reuses that managed assembly and changes the instruction
set for Native AOT. Separate native intermediate and output directories
keep each compiler response file, object and linked library with its
own build. The assembly name and the schema's library name stay fixed.

The platform target supplies the profile name and library extension.
For example, staging a Linux x64 bridge named `Example` adds
`Example.x86-64-v3.so` and `Example.x86-64-v3.probe.so` alongside
`Example.so` in `_native/linux-x64/`.
All three go through the same filename collision and architecture checks
as declared dependencies. The optional probe identifies the available
profile without adding a manifest or changing the binding schema.

The probes in `build/native/` are standalone libraries compiled for the
baseline. Windows and Linux share the CPUID checks. After confirming
OSXSAVE, the probe checks XCR0 for XMM and YMM state. Windows also has
to report AVX state support. On macOS, the probe queries `sysctlbyname`
for the instructions available to the process, including CSSC. This
avoids inferring support from a processor model or loading an optimized
Native AOT library as a test.

Keeping probes separate from the CPython buffer adapter lets scalar
packages dispatch without loading tensor support. The provider resolves
the path under its existing initialization lock. Once it publishes the
configured library, every call and release uses that library without
repeating detection.

## The runtime boundary

Each installed package has its own **provider**, which connects the embedded
schema to that package's native library. Python checks the schema version at
import. The provider loads the library on first use and configures its
ctypes signatures before making it available to other threads.

The runtime and the native exports divide responsibility for each call.

| Responsibility | Python side | Native side |
| --- | --- | --- |
| Public signature | Bind positional and keyword arguments and supply defaults | Invoke the selected managed member with concrete types |
| Input lifetime | Convert values, acquire buffers and keep them alive | Validate incoming representations and acquire any transferred references |
| Instance lifetime | Prevent close during invocation and result conversion | Resolve the handle and enforce the class's concurrency policy |
| Return value | Reconstruct an independent value or adopt shared storage | Write the result into caller-provided slots |
| Failure | Translate the error record and release temporary resources | Catch managed exceptions and return a failure status with diagnostics |

Most methods use ctypes and the shared conversion code. The C adapter handles
the extra work needed to acquire and expose numeric storage through Python's
buffer and DLPack protocols. Scalar and collection calls can run without
loading that adapter.

## What survives a call

**Copied values** have no shared identity. Strings, vectors and collections
travel in temporary buffers. The receiver constructs its own objects, so the
sender can release those buffers once conversion finishes. Nested collections
use one buffer per argument or result. [Collection codecs](collection-codecs.md)
explains how both runtimes interpret that buffer.

**Shared tensors** pass a descriptor containing the data address, element
type, shape, strides and access flags. A borrowed view is valid for one
call. An owned descriptor also carries a lease, a reference with a release
callback. A managed tensor can retain a separate reference, and a returned
NumPy array keeps one through its buffer owner. A lease keeps storage alive
but provides no synchronization for concurrent writes.

**Managed instances** stay in the native library that created them. Python
holds a handle containing a provider identity and a token. The provider
identity prevents a token from accidentally resolving to another package's
object. Two packages can share a NumPy array through standard protocols
while keeping their instance registries and cleanup functions independent.

## Why instance ownership spans both runtimes

Converting arguments can run arbitrary Python code. A conversion hook could
close the target instance or make another call on it. Python therefore
prepares arguments first, then checks the instance again and reserves it
through result conversion. A concurrent `close()` stops new reservations
and waits for existing ones.

The native registry independently protects the managed object. By default
only one native call can use an instance at a time. Opting into concurrency
allows calls from different threads to overlap. Same-thread reentry is
rejected under either policy. Release stops admission, waits for active calls
and removes the handle before running user disposal code. These protections
also apply to callers using the native entry points directly.

Failure can occur after ownership has moved. For example, a tensor argument
can be adopted successfully before the next argument fails validation. The
binding must release the adopted handle, while the caller remains responsible
for unconsumed inputs. The [ABI guide](abi-maintenance.md) specifies how both
sides recognize a transfer and clean up failures.

## Where to make a change

Edit the component that owns the behavior and regenerate the outputs. The
following entry points are relative to the repository root.

| Change | Start here |
| --- | --- |
| Discovery, validation or type mapping | `src/SharpBind.Generator`, especially `ContractReader`, `ContractValidator` and `TypeMapping` |
| Generated signatures, documentation or native calls | The generator's Python, C and native emitters, `BindingSchema` and `Templates/SupportExports.cs.txt` |
| Managed object lifetime, errors or value conversion | `src/SharpBind/Interop` |
| Public tensor operations and retained storage | `src/SharpBind/Tensors` |
| Python conversion, provider loading or instance lifetime | `python/common-runtime/src/sharpbind_runtime` |
| Buffer acquisition, DLPack and release callbacks | `python/common-runtime/native` |
| Project integration and wheel assembly | `build/SharpBind.targets`, `build/SharpBind.Native.targets` and `build/python/sharpbind_pack` |
| New binding projects | `templates/python` |

For changes that cross a language boundary, use the
[compatibility checklist](abi-maintenance.md#where-to-make-a-change)
and [test a freshly installed wheel](contributing.md#build-and-test).
