# PythonExportAttribute

`SharpBind.PythonExportAttribute` selects a public class, constructor or
ordinary method for binding. Apply `[PythonExport]` directly to each member
you want to expose. The attribute is not inherited.

## Accepted declarations

| Target | Effect and constraints |
| --- | --- |
| Nongeneric class | Enables instance binding or overrides the class name. At most one attribute. Members still need their own attributes. |
| Generic class | One attribute per closed specialization. Each requires a distinct `Name` and a full set of type arguments. |
| Constructor | Becomes `__init__`. Requires an exported concrete class. Only one exported constructor per class. |
| Instance method | Requires an exported class and an exported constructor. |
| Static method | Can opt in its nongeneric containing class by itself. A static-only API has no instance lifetime methods. |

The containing type must be publicly visible. Methods must be synchronous,
nongeneric and compatible with Native AOT. The generator rejects special
members such as accessors, by-reference parameters, `params` and exported
classes or members marked `RequiresDynamicCode`. See
[supported signatures](../supported-types.md#unsupported-signatures).

## Constructors and properties

| Member | Meaning |
| --- | --- |
| `PythonExport()` | Exports a nongeneric class or a member, including a member of a specialized class |
| `PythonExport(params Type[] typeArguments)` | Supplies closed generic arguments on a class, in declaration order. For a nested type, supply the containing type's arguments first. |
| `TypeArguments` | Read-only array of supplied types. Defaults to an empty array. All types must satisfy the class constraints. |
| `Name` | Explicit Python class or method name. Omit for the default naming rules. Constructors cannot be renamed. |
| `ConcurrentCalls` | Class option, default `false`. When `true`, calls on one instance may overlap. Closing still waits for active calls. Same-thread reentry during a native call remains forbidden. |

See [generic specializations](../exporting-apis.md#specialize-a-generic-class)
for a complete declaration.

## Requiring writable tensor inputs

Apply `[WritableTensor]` to a `Tensor<T>` parameter of an exported method or
constructor when it requires writable C-contiguous storage. The generated
binding requests write access and validates the layout before invocation.
The parameter remains retainable. The generator rejects this attribute on
other parameter types. See [parallel requests](../tensors.md#coordinate-parallel-requests)
for a dataset that shares writable storage.

## Name resolution

Class names default to their C# spelling. Method and parameter names are
converted to snake_case. Explicit `Name` values are used as supplied.

```csharp
[PythonExport(Name = "identity_int")]
public static int Identity(int userInput) => userInput;
```

The Python signature is `identity_int(user_input: int) -> int`. To change
a keyword parameter, rename the C# parameter or introduce a facade. XML
comments describe the generated signature and cannot rename its parameters.

- Class and method names must start with an ASCII letter and contain only
  ASCII letters, digits and underscores. Python keywords, `close`, `closed`
  and generated lifecycle names are reserved.
- A parameter that would collide with a reserved name, `self` or `cls` gains
  a trailing underscore. For example, C# `@class` becomes Python `class_`.
- Class names must be unique across the module, method names within a class
  and parameter names within a signature. Overloads need distinct names.

## Optional arguments

Trailing C# default values become Python defaults. A null default requires
a nullable input contract. A nullable declaration without a default still
requires an argument. Nonfinite floating-point defaults are rejected even
though callers can supply NaN or infinity at runtime.
