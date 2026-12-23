# SharpBind's private Python runtime

Each generated wheel contains a private `<module>._sharpbind` package. The
generated wrappers provide the public API. The private runtime uses their
embedded schema to convert arguments, load the matching native library,
translate failures and manage the lifetimes of results and instances.

The Python implementation in `src/sharpbind_runtime` handles ordinary calls
through ctypes. The C adapter in `native` connects Python buffers and DLPack
producers to the tensor ABI. These components share record layouts and
ownership rules with `SharpBind.Interop` in the managed library.

SharpBind ships these sources in NuGet. The helpers in
`build/python/sharpbind_pack` compile the adapter and bundle the runtime at
wheel build time. There is no separate runtime distribution to install.

See [architecture](../../docs/architecture.md) for the division of
responsibilities and [ABI maintenance](../../docs/abi-maintenance.md) before
changing representations or release rules.
