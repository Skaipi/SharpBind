using System.Reflection;

namespace SharpBind.Generator;

/// <summary>Maps managed types to their logical and native representations.</summary>
internal static class TypeMapping
{
    private const string ReadOnlyTensorViewName = "SharpBind.ReadOnlyTensorView`1";
    private const string TensorViewName = "SharpBind.TensorView`1";
    private const string TensorName = "SharpBind.Tensor`1";

    private static readonly BindingType VoidType = new(LogicalTypeKind.Void, LogicalElement.Void,
        new NativeRepresentation("void", "void", "void", "void", "void"));

    private static readonly NativeRepresentation Bytes = new("byte", "byte", "uint8_t", "c_uint8", "uint8");
    private static readonly BindingType StringType = new(LogicalTypeKind.String, LogicalElement.Utf8,
        Bytes with { Managed = "string" });
    private static readonly BindingType NullableStringType = new(LogicalTypeKind.String, LogicalElement.Utf8,
        StringType.Representation, nullable: true);

    public static BindingType Map(Type type, bool isResult) => Map(type, isResult, null);

    public static BindingType Map(NullabilityInfo info, bool isResult, bool requireWritable = false) =>
        Map(info.Type, isResult, info, requireWritable);

    private static NullabilityState Nullability(NullabilityInfo? info, bool isResult)
    {
        if (info is null) return NullabilityState.NotNull;
        return isResult ? info.ReadState : info.WriteState;
    }

    private static BindingType Map(Type type, bool isResult, NullabilityInfo? info, bool requireWritable = false)
    {
        if (requireWritable && (!type.IsGenericType || type.GetGenericTypeDefinition().FullName != TensorName))
            throw new BindingValidationException("[WritableTensor] can only be applied to a Tensor<T> parameter.");

        var state = Nullability(info, isResult);
        bool nullable = !type.IsValueType && state != NullabilityState.NotNull;

        if (type.IsGenericType)
        {
            var definition = type.GetGenericTypeDefinition().FullName;
            if (definition is ReadOnlyTensorViewName or TensorViewName or TensorName)
            {
                if (state == NullabilityState.Nullable)
                    throw new NotSupportedException("Tensor owners must be non-null.");
                return MapTensor(type, definition, isResult, requireWritable);
            }

            if (CollectionType(definition) is { } collection)
                return MapCollection(type, collection.Kind, collection.Construction, nullable, isResult, info);
        }

        if (type == typeof(void)) return VoidType;
        if (type == typeof(string)) return nullable ? NullableStringType : StringType;

        return type.IsArray ? MapArray(type, nullable) : MapPrimitive(type);
    }

    // One declaration determines both the logical container and its managed construction.
    private static (LogicalTypeKind Kind, CollectionConstruction Construction)? CollectionType(string? definition) =>
        definition switch
        {
            "System.Collections.Generic.List`1" or
            "System.Collections.Generic.IList`1" or
            "System.Collections.Generic.IReadOnlyList`1" or
            "System.Collections.Generic.ICollection`1" or
            "System.Collections.Generic.IReadOnlyCollection`1" or
            "System.Collections.Generic.IEnumerable`1" => (LogicalTypeKind.List, CollectionConstruction.ReuseItems),

            "System.Collections.Generic.Queue`1" or
            "System.Collections.Generic.LinkedList`1" or
            "System.Collections.ObjectModel.Collection`1" or
            "System.Collections.ObjectModel.ReadOnlyCollection`1" => (LogicalTypeKind.List, CollectionConstruction.FromItems),

            "System.Collections.Generic.Stack`1" => (LogicalTypeKind.List, CollectionConstruction.Stack),

            "System.Collections.Generic.HashSet`1" or
            "System.Collections.Generic.SortedSet`1" => (LogicalTypeKind.Set, CollectionConstruction.FromItems),

            "System.Collections.Generic.ISet`1" or
            "System.Collections.Generic.IReadOnlySet`1" => (LogicalTypeKind.Set, CollectionConstruction.HashSet),

            "System.Collections.Generic.Dictionary`2" or
            "System.Collections.Generic.IDictionary`2" or
            "System.Collections.Generic.IReadOnlyDictionary`2" => (LogicalTypeKind.Dictionary, CollectionConstruction.ReuseItems),

            "System.Collections.Generic.SortedDictionary`2" or
            "System.Collections.Generic.SortedList`2" or
            "System.Collections.ObjectModel.ReadOnlyDictionary`2" => (LogicalTypeKind.Dictionary, CollectionConstruction.FromItems),
            _ => null
        };

    private static BindingType MapCollection(Type type, LogicalTypeKind kind, CollectionConstruction construction,
        bool nullable, bool isResult, NullabilityInfo? info)
    {
        var arguments = type.GetGenericArguments();
        var item = Map(arguments[^1], isResult, info?.GenericTypeArguments[^1]);
        if (item.Kind is not (LogicalTypeKind.Scalar or LogicalTypeKind.String) && !item.IsCollection)
            throw new NotSupportedException("Collection elements must be scalars, strings or supported collections.");

        BindingType? key = null;
        if (kind == LogicalTypeKind.Dictionary)
        {
            if (Nullability(info?.GenericTypeArguments[0], isResult) == NullabilityState.Nullable)
                throw new NotSupportedException("Dictionary keys must be non-null.");
            // Oblivious metadata still requires a non-null key.
            key = Map(arguments[0], isResult);
        }

        var hashable = kind == LogicalTypeKind.Set ? item : key;
        if (hashable is not null && hashable.Kind is not (LogicalTypeKind.Scalar or LogicalTypeKind.String))
            throw new NotSupportedException("Dictionary keys and set elements must be scalars or strings so Python can hash them.");

        string[] names = key is null ? [item.AnnotatedTypeName] : [key.ManagedTypeName, item.AnnotatedTypeName];
        var representation = Bytes with { Managed = CSharpTypeNames.Format(type, names) };
        return new BindingType(kind, nullable, representation, construction, item, key);
    }

    private static BindingType MapTensor(Type type, string definition, bool isResult, bool requireWritable)
    {
        var isOwner = definition == TensorName;

        if (isResult && !isOwner)
        {
            throw new NotSupportedException(
                "Borrowed views are inputs only; use a tensor owner for results.");
        }

        var element = Map(type.GetGenericArguments()[0], isResult: false);
        EnsureNumericScalar(element, "Tensor elements");

        var access = definition == TensorViewName || requireWritable
            ? TensorAccess.Writable
            : TensorAccess.ReadOnly;

        var lifetime = isOwner
            ? TensorLifetime.Retainable
            : TensorLifetime.Borrowed;

        var representation = element.Representation with { Managed = CSharpTypeNames.Format(type) };
        return new BindingType(LogicalTypeKind.Tensor, element.Logical.Element, representation,
            access: access, lifetime: lifetime);
    }

    private static BindingType MapArray(Type type, bool nullable)
    {
        var elementType = type.GetElementType()!;

        if (type.GetArrayRank() != 1 || elementType.IsArray)
        {
            throw new NotSupportedException(
                $"{type}: only numeric vectors are copied; " +
                "use a tensor view for multidimensional inputs.");
        }

        var element = Map(elementType, isResult: false);
        EnsureNumericScalar(element, "Array elements");

        var representation = element.Representation with { Managed = CSharpTypeNames.Format(type) };
        return new BindingType(LogicalTypeKind.Array, element.Logical.Element, representation, nullable);
    }

    // Match by full name to support isolated assembly load contexts.
    private static BindingType MapPrimitive(Type type)
    {
        return type.FullName switch
        {
            "System.Boolean" => Scalar(
                LogicalElement.Bool,
                new NativeRepresentation(
                    Managed: "bool",
                    Native: "byte",
                    C: "uint8_t",
                    Ctypes: "c_uint8",
                    Dtype: "bool")),

            "System.SByte" => Scalar(
                LogicalElement.Int8,
                new NativeRepresentation(
                    Managed: "sbyte",
                    Native: "sbyte",
                    C: "int8_t",
                    Ctypes: "c_int8",
                    Dtype: "int8")),

            "System.Byte" => Scalar(
                LogicalElement.UInt8,
                new NativeRepresentation(
                    Managed: "byte",
                    Native: "byte",
                    C: "uint8_t",
                    Ctypes: "c_uint8",
                    Dtype: "uint8")),

            "System.Int16" => Scalar(
                LogicalElement.Int16,
                new NativeRepresentation(
                    Managed: "short",
                    Native: "short",
                    C: "int16_t",
                    Ctypes: "c_int16",
                    Dtype: "int16")),

            "System.UInt16" => Scalar(
                LogicalElement.UInt16,
                new NativeRepresentation(
                    Managed: "ushort",
                    Native: "ushort",
                    C: "uint16_t",
                    Ctypes: "c_uint16",
                    Dtype: "uint16")),

            "System.Int32" => Scalar(
                LogicalElement.Int32,
                new NativeRepresentation(
                    Managed: "int",
                    Native: "int",
                    C: "int32_t",
                    Ctypes: "c_int32",
                    Dtype: "int32")),

            "System.UInt32" => Scalar(
                LogicalElement.UInt32,
                new NativeRepresentation(
                    Managed: "uint",
                    Native: "uint",
                    C: "uint32_t",
                    Ctypes: "c_uint32",
                    Dtype: "uint32")),

            "System.Int64" => Scalar(
                LogicalElement.Int64,
                new NativeRepresentation(
                    Managed: "long",
                    Native: "long",
                    C: "int64_t",
                    Ctypes: "c_int64",
                    Dtype: "int64")),

            "System.UInt64" => Scalar(
                LogicalElement.UInt64,
                new NativeRepresentation(
                    Managed: "ulong",
                    Native: "ulong",
                    C: "uint64_t",
                    Ctypes: "c_uint64",
                    Dtype: "uint64")),

            "System.Single" => Scalar(
                LogicalElement.Float32,
                new NativeRepresentation(
                    Managed: "float",
                    Native: "float",
                    C: "float",
                    Ctypes: "c_float",
                    Dtype: "float32")),

            "System.Double" => Scalar(
                LogicalElement.Float64,
                new NativeRepresentation(
                    Managed: "double",
                    Native: "double",
                    C: "double",
                    Ctypes: "c_double",
                    Dtype: "float64")),

            _ => throw new NotSupportedException(
                $"Unsupported binding type: {type}.")
        };
    }

    private static BindingType Scalar(LogicalElement element, NativeRepresentation representation) =>
        new(LogicalTypeKind.Scalar, element, representation);

    private static void EnsureNumericScalar(BindingType type, string description)
    {
        if (type.Kind != LogicalTypeKind.Scalar || type.Logical.Element == LogicalElement.Bool)
            throw new NotSupportedException($"{description} must be numeric primitives.");
    }
}
