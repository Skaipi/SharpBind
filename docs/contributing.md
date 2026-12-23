# Contributing to SharpBind

Start with the [architecture overview](architecture.md) to identify which
component owns the behavior you want to change. Edit the generator or
runtime sources and regenerate the bindings. A passing managed test checks
one part of that work. An installed-wheel test also checks that the generated
Python, private runtime and compiled library work together.

## Build and test

Use the .NET 10 SDK for repository development, conventional 64-bit CPython
3.11–3.14 with development headers, a C compiler and the
[Native AOT prerequisites](https://learn.microsoft.com/en-us/dotnet/core/deploying/native-aot/)
for your host. Consumer bridge projects support .NET 9 and later.

Run these commands from the repository root in an activated Python virtual
environment.

```shell
python -m pip install "hatchling>=1.27,<2" "twine>=6" "setuptools>=77" numpy
dotnet test tests/SharpBind.Tests/SharpBind.Tests.csproj --filter "TestCategory!=BuildIntegration"
python -m unittest discover -s tests -p "test_*.py" -v
python tests/package_smoke.py
```

The filtered managed suite skips tests that launch the generator or MSBuild
in another process. The Python unit tests use the packaging helpers directly
and require no installed fixture. The smoke test builds from source using
project references, installs fresh wheels in isolated environments and runs
the integration suite with .NET absent from `PATH`.

The fixture exercises the exported API. A second package checks isolation
and array exchange between packages. A third exercises scalars and
collections without NumPy. The smoke test downloads a compatible NumPy wheel
before installing the numerical packages offline.

### Choose checks for a change

| If you change… | Check these behaviors |
| --- | --- |
| Discovery, validation or emission | Valid and rejected declarations, annotations, defaults and agreement between runtime signatures and stubs |
| Argument or result conversion | Boundary values, nullability, error translation and successful and failed conversions through a fresh wheel |
| Handles or storage ownership | Close during active calls, cleanup after partial acquisition, retained tracebacks and exactly-once release |
| Generator CLI or MSBuild targets | Run the unfiltered managed suite to include child-process diagnostics and build integration |
| NuGet contents, template or packaging | Run the full package test below to exercise a new consumer |
| Native layout, type IDs or ownership conventions | Follow [ABI maintenance](abi-maintenance.md) and check the compiled adapter as well as managed layouts |

Add focused managed regressions in `tests/SharpBind.Tests` and installed API
cases in `tests/integration`. Prefer assertions about observable behavior.
Use known byte sequences or explicit field offsets where representation is
part of the contract.

## Build local packages

To test the same installation path a library author uses, run the full
managed suite and the template-based smoke test.

```shell
dotnet test tests/SharpBind.Tests/SharpBind.Tests.csproj
python tests/package_smoke.py --full
```

The full test packs SharpBind into a NuGet package, installs the template
in an isolated directory and restores a new consumer from the local package.
It also removes a temporary export and rebuilds. The obsolete method must
disappear from the generated bindings while handwritten Python code survives.

### Find the packages

Each successful smoke test writes `artifacts/latest-build.json`. Inspect this
manifest to locate the exact outputs of that run.

```shell
python -m json.tool artifacts/latest-build.json
```

Use the values of `workspace` and `wheels` in place of `<workspace>` and
`<wheels>` below. The package and template paths require `full` to be `true`.

| Location | Contents |
| --- | --- |
| `<wheels>/sharpbind_fixture-*.whl` | Primary API fixture and its private runtime |
| `<wheels>/sharpbind_peer-*.whl` | Independent package for cross-package tests |
| `<wheels>/sharpbind_scalar-*.whl` | Package tested without NumPy |
| `<workspace>/consumer-test` | Isolated installations and integration tests |
| `<workspace>/packages/SharpBind.<version>.nupkg` | Managed library, generator, build support and template |
| `<workspace>/NuGet.Config` | Local SharpBind package source and workspace-specific NuGet cache |
| `<workspace>/template-hive` | Isolated template installation |
| `<workspace>/Managed` and `<workspace>/python` | Consumer projects created by the full check |

For a quick inspection of generated Python, use
`artifacts/fixtures/sharpbind_fixture/_bindings.py` and `_bindings.pyi`.
These are copies from the last successful smoke test.

### Try the local packages in a new project

Create a fresh subdirectory under the full test's workspace. The parent
`NuGet.Config` directs restores to the local package. Substitute the version
from the `.nupkg` filename and the absolute workspace path in these commands.

```shell
cd "<workspace>"
mkdir trial
cd trial
dotnet new classlib -n Example
dotnet add Example/Example.csproj package SharpBind --version <version>
```

Follow [Create the C# API](getting-started.md#create-the-c-api) to replace
`Example/Class1.cs` with the counter and enable XML documentation.
Use the isolated template installation from the test when scaffolding the
bridge.

```shell
dotnet new sharpbind-python -n ExampleNative -o python --module example_lib --library ../../Example/Example.csproj --debug:custom-hive "<workspace>/template-hive"
dotnet msbuild python/native/ExampleNative.csproj -restore -t:SharpBindPackage -p:Configuration=Release -p:SharpBindLocalWheel=true
python -m pip install --no-index --find-links python/dist --force-reinstall example-lib
```

Continue with [Check the installed class](getting-started.md#check-the-installed-class).
After editing the trial library, rebuild and reinstall its wheel. After
changing SharpBind itself, run `--full` again from the repository root and
use the new workspace to avoid reusing cached packages.

## Check a release build

Ordinary smoke tests skip platform repair. To exercise release packaging,
install `abi3audit` and the [repair tools for your platform](configuration.md#wheel-builds)
in the build environment.

```shell
python -m pip install abi3audit
python tests/package_smoke.py --audit
```

This includes the full template check, prepares release wheels and runs
`abi3audit --strict` and `twine check --strict` before installation. Verify
that the manifest records `audited` as `true`.

To test the same wheels on other installed interpreters, supply each path
to the matrix runner. By default it reads the latest successful manifest.

```shell
python tests/python_matrix.py --python /path/to/python3.11 --python /path/to/python3.12
```

## Code conventions

Use the repository's `.editorconfig` for C# and `.clang-format` for native C.
Keep ownership changes and failure cleanup visible, and explain protocol
constraints in comments. Format Python sources with Black from the repository
root.

```shell
python -m pip install black
python -m black --exclude '/(artifacts|bin|obj)/' build/python python/common-runtime/src tests
```

## Documentation checks

Use relative Markdown links inside `docs/`. Keep the
[attribute reference](reference/python-export-attribute.md) aligned with the
public attribute, and verify tutorial commands against a newly generated
project when the build changes.

```shell
dotnet tool restore
dotnet docfx docs/docfx.json --warningsAsErrors
```

Review the rendered site in `docs/_site/`. Check navigation and fragment
links as well as build warnings. Edit the Markdown sources and `docs/toc.yml`
to change the site.
