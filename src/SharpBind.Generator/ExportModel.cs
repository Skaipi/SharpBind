namespace SharpBind.Generator;

/// <summary>Backend spellings resolved during discovery, before either emitter runs.</summary>
internal record NativeRepresentation(string Managed, string Native, string C, string Ctypes, string Dtype);

/// <summary>How decoded items become the declared managed container.</summary>
internal enum CollectionConstruction { ReuseItems, FromItems, HashSet, Stack }

/// <summary>A logical value and the concrete types and operations needed to bind it.</summary>
internal sealed record BindingType
{
    public LogicalType Logical { get; }
    public NativeRepresentation Representation { get; }
    public BindingType? Item { get; }
    public BindingType? Key { get; }
    public CollectionConstruction? Construction { get; }

    public BindingType(LogicalTypeKind kind, LogicalElement element, NativeRepresentation representation,
        bool nullable = false, TensorAccess access = TensorAccess.ReadOnly, TensorLifetime lifetime = TensorLifetime.Borrowed)
    {
        Logical = new LogicalType(kind, element, nullable, access, lifetime);
        Representation = representation;
    }

    public BindingType(LogicalTypeKind kind, bool nullable, NativeRepresentation representation,
        CollectionConstruction construction, BindingType item, BindingType? key)
    {
        // Collections describe their contents through Item and Key.
        Logical = new LogicalType(kind, LogicalElement.Void, nullable, Item: item.Logical, Key: key?.Logical);
        Representation = representation;
        Construction = construction;
        Item = item;
        Key = key;
    }

    public LogicalTypeKind Kind => Logical.Kind;
    public string ManagedTypeName => Representation.Managed;
    public string AnnotatedTypeName => Logical.Nullable ? ManagedTypeName + "?" : ManagedTypeName;
    public string NativeTypeName => Representation.Native;
    public string CTypeName => Representation.C;
    public string CtypesName => Representation.Ctypes;
    public string NumpyDtype => Representation.Dtype;
    public bool IsCollection => Item is not null;
    public bool IsBuffer => Kind is LogicalTypeKind.Array or LogicalTypeKind.String || IsCollection;
    public bool IsTensorOwner => Kind == LogicalTypeKind.Tensor && Logical.Lifetime == TensorLifetime.Retainable;
}

/// <summary>Represent argument of a function under Python, Common Runtime, and Dotnet.</summary>
internal record ExportArgument(string Name, string NativeName, string SourceName, BindingType Type, bool Optional, object? DefaultValue);

/// <summary>Represents callable method under Python, Common Runtime, and Dotnet</summary>
internal record ExportMethod(string Name, string EntryPoint, string ManagedName, bool IsConstructor, bool IsStatic, BindingType Result, ExportArgument[] Arguments, string Documentation);

/// <summary>Represents a class under Python, Common Runtime, and Dotnet</summary>
internal record ExportClass(string Name, string Prefix, string ManagedTypeName, ExportMethod[] Methods, string Documentation, bool ConcurrentCalls = false)
{
    public bool HasInstances => Methods.Any(m => m.IsConstructor || !m.IsStatic);
}
