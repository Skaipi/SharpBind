# Configuration and build integration

A SharpBind project has three sources of configuration. The **managed
library** selects exports with `[PythonExport]`. The **native bridge**
references that library and compiles the generated entry points. The
**Python project** defines how users install and import the package.
The [project template](getting-started.md#build-the-python-package)
connects all three.

## Names and project layout

The package name used by `pip`, the import name and the native library
filename can differ. The tutorial uses these settings.

| Name | Source | Example |
| --- | --- | --- |
| Python distribution | `[project].name` in `pyproject.toml` | `example-lib` |
| Python import | `[tool.sharpbind].module` in `pyproject.toml` | `example_lib` |
| Native library | Bridge `AssemblyName` plus the platform extension | `ExampleNative.dll` on Windows |
| Managed input | `SharpBindInputProject` and its matching `ProjectReference` | `../../Example/Example.csproj` relative to `python/native/` |

The template derives the distribution name by replacing underscores in the
module name with hyphens. The module must be a single ASCII Python identifier,
and may start with an underscore. Use a native assembly name beginning with
an ASCII letter and containing only letters, digits and underscores. The
managed assembly's simple name and exported names determine native entry
point identities. Changing the distribution name alone leaves them unchanged.

Keep handwritten Python code in `src/<module>/` under the Python project.
The package must contain `__init__.py`. The template re-exports generated
classes there, so you can add convenience functions alongside them.
The build reserves `_bindings.py`, `_bindings.pyi`, `py.typed`, `_native/`
and `_sharpbind/`. It rejects stale copies of these in the source package.

## Wheel builds

Run the bridge project's `SharpBindPackage` target from the directory
containing the tutorial's `python/` project. This command uses release
packaging, including platform repair where applicable.

```shell
python -m pip install "hatchling>=1.27,<2" "twine>=6" "setuptools>=77"
dotnet msbuild python/native/ExampleNative.csproj -restore -t:SharpBindPackage -p:Configuration=Release
```

Build each wheel on its target OS and architecture with a conventional
64-bit CPython interpreter, development headers, a C compiler and .NET
Native AOT tools. SharpBind uses the CPython 3.11 Stable ABI
(`cp311-abi3`). Free-threaded
interpreters are unsupported. Any explicit `RuntimeIdentifier` must match
the Python build host.

| Release host | Runtime identifier | Extra release prerequisites |
| --- | --- | --- |
| Windows x64 | `win-x64` | None |
| Linux x64, glibc 2.28+ | `linux-x64` | `manylinux_2_28` environment, `auditwheel>=6`, `patchelf>=0.14` |
| Apple Silicon, macOS 14+ | `osx-arm64` | `delocate>=0.12` |

The target publishes the native library into fresh staging, compiles the
private CPython adapter with Setuptools and builds the wheel with Hatchling.
It checks native architecture and validates wheel metadata with
`twine check --strict` before placing the wheel in the output directory.
Use `-p:SharpBindLocalWheel=true` to skip platform repair during development.
`Configuration=Release` controls the .NET build independently of that switch.

The NuGet package supplies SharpBind's build helpers. Installing NumPy is
unnecessary for packaging. For a vector or tensor API, the packager adds
`numpy>=1.26` unless the project already declares an unconditional NumPy
dependency. Scalar and collection APIs alone add no NumPy requirement.

Use MSBuild to create wheels. Direct `python -m build`, editable installs
and source distributions are unsupported.

## MSBuild properties

Set project properties in the project that performs the relevant build.
The packaging target starts a separate native publish with fresh output
paths. Put persistent generator settings such as strict documentation in
the bridge project so the inner publish also sees them.

### Packaging and native generation

| Property | Meaning and default |
| --- | --- |
| `SharpBindInputProject` | Managed project to inspect. Supply a matching `ProjectReference` that resolves to one built assembly. |
| `SharpBindPythonProject` | Directory containing `pyproject.toml`. Defaults to the bridge project's parent. |
| `SharpBindPythonExecutable` | Interpreter with the required build tools. Defaults to `python` on `PATH`. Use an absolute path to select a virtual environment. |
| `SharpBindWheelOutput` | Destination for the validated wheel. Defaults to `dist/` in the Python project. |
| `SharpBindLocalWheel` | Skip platform repair when `true`. Defaults to `false`. |
| `SharpBindCpuDispatch` | Optional [CPU profile](#automatic-cpu-dispatch) for a second Native AOT build. Leave empty for a single library. |
| `SharpBindPythonModuleName` | Overrides `[tool.sharpbind].module` for packaging. Must match the module directory under `src/`. |
| `SharpBindNativeOutput` | Directory for generated C#, C header and schema. Defaults under the bridge's `obj/SharpBind/` for direct builds. Packaging uses temporary staging. |
| `SharpBindStrictDocumentation` | When `true`, reject missing summaries and parameter descriptions. Defaults to non-strict checks. |
| `SharpBindGeneratorPath` | Override the generator DLL supplied by NuGet, typically for source development. |

Relative project and output paths in the bridge are resolved from its project
directory. The template pins the SharpBind NuGet version. When upgrading,
keep the library and bridge references aligned.

### Generating wrappers during a managed build

Set the module name on the **managed library** to inspect generated Python
signatures during an ordinary `dotnet build`. This step produces wrappers
and typing files. A usable wheel still requires native publication and
the bundled private support.

```xml
<PropertyGroup>
  <SharpBindPythonModuleName>example_lib</SharpBindPythonModuleName>
  <GenerateDocumentationFile>true</GenerateDocumentationFile>
</PropertyGroup>
```

| Property | Meaning and default |
| --- | --- |
| `SharpBindGeneratePython` | Generate after a managed build. Enabled by default when a module name is set. |
| `SharpBindPythonOutput` | Root directory, defaulting to `artifacts/sharpbind/<configuration>/<framework>` under the managed project |
| `SharpBindPythonPackageOutput` | Package directory, defaulting to `<SharpBindPythonOutput>/python/<module>` |
| `SharpBindNativeLibraryName` | Native library name expected by these wrappers. Defaults to the managed `AssemblyName` followed by `Native`. |

## Native compilation

The bridge targets .NET 9 or later. The template derives its target framework
from the selected SDK's major version. A `global.json` can select the SDK,
or you can replace the bridge's `TargetFramework` expression with a compatible
target such as `net10.0`. Normal project-reference resolution chooses the
managed input framework, which can be older than the bridge's.

The bridge enables self-contained Native AOT publication. SharpBind's targets
configure shared-library output, unsafe compilation, disabled runtime
marshalling and optimization defaults. The default configuration treats
Native AOT compiler warnings as errors. Check trimming, reflection and
application-specific dependencies before releasing a wheel.

Declare each additional native library as a `SharpBindNativeDependency`
item in the bridge project. Filenames must be distinct, including the
bridge itself. The build validates the library format and architecture.
Globalization is an application decision. Linux applications that rely on
ICU must arrange for it to be available, or choose invariant globalization
if that meets their requirements.

### Automatic CPU dispatch

Enable dispatch in the **bridge** after setting `RuntimeIdentifier`. Choose
the property group for each platform where your application benefits from
the additional instructions. Build with `SharpBindPackage` as usual.

```xml
<PropertyGroup Condition="'$(RuntimeIdentifier)' == 'win-x64' or '$(RuntimeIdentifier)' == 'linux-x64'">
  <SharpBindCpuDispatch>x86-64-v3</SharpBindCpuDispatch>
</PropertyGroup>
<PropertyGroup Condition="'$(RuntimeIdentifier)' == 'osx-arm64'">
  <SharpBindCpuDispatch>apple-m5</SharpBindCpuDispatch>
</PropertyGroup>
```

| Runtime identifier | Profile | Bridge target | Additional instructions |
| --- | --- | --- | --- |
| `win-x64`, `linux-x64` | `x86-64-v3` | .NET 9 or later | AVX2, FMA and the rest of the v3 profile |
| `osx-arm64` | `apple-m5` | .NET 11 or later | Common Short Sequence Compression (CSSC) over the Apple M1 baseline |

On Apple Silicon, Native AOT already targets the Apple M1 instruction set,
including Advanced SIMD. The .NET 11 [compiler profiles](https://github.com/dotnet/runtime/blob/v11.0.0/src/coreclr/tools/Common/JitInterface/ThunkGenerator/InstructionSetDesc.txt)
for M2 through M4 have the same instruction set as M1. The M5 profile adds
scalar instructions. Code that explicitly uses x86 intrinsics still needs
a portable or ARM implementation to use SIMD on Apple Silicon.

The wheel includes the normal Native AOT build for the bridge's target
framework, the requested optimized build and a small CPU probe. Leave
`IlcInstructionSet` and direct `--instruction-set` arguments
unset. The build host's CPU does not determine the portable baseline.
Requesting a profile for an unsupported platform or framework fails the build.

Python imports and type hints stay the same. On first use the provider
selects the optimized library only when the processor and operating system
support the full profile. An unavailable probe selects the portable library. A
missing library, loader failure or missing export in the selected build
still raises an error.

Budget for another native compilation and roughly another compressed copy
of the bridge in the wheel. Both implementations share the same declared
native dependencies. Those dependencies must also work on the baseline
processor. Measure the benefit on your workload before enabling dispatch.
