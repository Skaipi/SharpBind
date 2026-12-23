# SharpBind integration fixture

This package exercises generated Python bindings against a compiled Native
AOT library. Keep handwritten Python code in `src/sharpbind_fixture` so the
packaging checks can verify that regeneration preserves it.

Run `python tests/package_smoke.py` from the repository root to build the
fixture with the `SharpBindPackage` target on
`tests/NativeFixture/NativeFixture.csproj` and test the installed wheel in
a fresh environment. See the [contributor guide](../../docs/contributing.md)
for the full template and NuGet checks.
