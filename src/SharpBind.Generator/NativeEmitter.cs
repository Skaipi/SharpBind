namespace SharpBind.Generator;

/// <summary>Renders one C# native export file.</summary>
internal class NativeEmitter(ExportClass[] classes)
{
    private readonly CodeBuilder code = new(CodeRules.CSharp);
    private readonly Dictionary<BindingType, string> collectionCodecs = new();
    private int exportIndex;
    private bool emitted;

    internal string Emit()
    {
        if (emitted) throw new InvalidOperationException("An emitter can only render one file.");
        emitted = true;

        code.Line("#nullable enable");
        code.Line("using System;");
        code.Line("using System.Runtime.CompilerServices;");
        code.Line("using System.Runtime.InteropServices;");
        code.Line("using SharpBind.Interop;");
        code.Line("namespace SharpBind.Generated;");
        code.BlankLine();

        using (code.ScopeStatement("internal static unsafe class NativeExports"))
        {
            code.Line("private static readonly ObjectHandles ObjectHandles = new();");
            code.Line("private static readonly NativeErrors NativeErrors = new();");
            code.Line("private static readonly CopiedValues CopiedValues = new();");
            EmitCollectionCodecs();
            code.Lines(GenerationFiles.ReadTemplate("SupportExports.cs.txt"));
            code.BlankLine();
            foreach (var cls in classes)
            {
                if (cls.HasInstances) EmitRelease(cls);

                foreach (var method in cls.Methods)
                    EmitMethod(cls, method);
            }
        }
        return code.ToString();
    }

    private void EmitMethod(ExportClass cls, ExportMethod method)
    {
        var parameters = new List<string>();
        if (!method.IsStatic && !method.IsConstructor) parameters.Add(CsharpTypes.ThisSignature);
        foreach (var arg in method.Arguments)
            parameters.AddRange(CsharpTypes.TypeSignature(arg.Type, arg.NativeName));
        if (method.IsConstructor) parameters.Add(CsharpTypes.ConstructorResultSignature);
        parameters.AddRange(CsharpTypes.ResultSignature(method.Result));
        parameters.Add(CsharpTypes.ErrorSignature);

        code.Line(Attribute(method.EntryPoint));
        using (code.ScopeStatement($"public static int Export{exportIndex++}({string.Join(", ", parameters)})"))
        {
            using (code.ScopeStatement("try"))
            {
                code.Line("NativeErrors.Begin(error);");
                EmitResultInitialization(method);

                if (!method.IsStatic && !method.IsConstructor)
                    code.Line($"using var instance = ObjectHandles.Enter<{cls.ManagedTypeName}>(handle);");

                // Every acquired argument is released on all exits, including later argument failures.
                // Application code calls Retain() for any reference it needs beyond this invocation.
                foreach (var argument in method.Arguments.Where(a => a.Type.IsTensorOwner))
                {
                    var acquire = argument.Type.Logical.Access == TensorAccess.Writable ? "AcquireWritable" : "Acquire";
                    code.Line($"using var {argument.NativeName}Tensor = TensorInterop.{acquire}<{argument.Type.NativeTypeName}>({argument.NativeName});");
                }

                EmitInvocation(cls, method);
                code.Line("return 0;");
            }
            EmitCatch();
        }
    }

    private void EmitInvocation(ExportClass cls, ExportMethod method)
    {
        string call = Invocation(method, cls.ManagedTypeName);
        if (method.IsConstructor)
            code.Line($"*result = ObjectHandles.Add({call}, {(cls.ConcurrentCalls ? "true" : "false")});");
        else if (method.Result is { Kind: not LogicalTypeKind.Void } result)
        {
            if (result.Kind == LogicalTypeKind.Tensor)
            {
                // Detach before call-owned arguments are disposed, allowing a method to
                // return its input handle directly. The output using cleans up if detach fails.
                code.Line($"using var output = {call};");
                code.Line("*result = TensorInterop.Detach(output);");
            }
            else if (result.IsCollection)
            {
                code.Line($"CopiedValues.WriteCollection({call}, result, resultLength, {collectionCodecs[result]});");
            }
            else if (result.IsBuffer)
            {
                string writer = result.Kind == LogicalTypeKind.String ? "WriteString" : "WriteArray";
                string nullable = result.Logical.Nullable ? "true" : "false";
                code.Line($"CopiedValues.{writer}({call}, result, resultLength, {nullable});");
            }
            else
            {
                string conversion = result.Logical.Element == LogicalElement.Bool ? " ? (byte)1 : (byte)0" : "";
                code.Line($"*result = {call}{conversion};");
            }
        }
        else
            code.Line($"{call};");
    }

    private void EmitResultInitialization(ExportMethod method)
    {
        if (method.IsConstructor || method.Result.Kind != LogicalTypeKind.Void)
        {
            // Failed conversion or invocation must leave no stale ownership token in
            // the caller's result slot; cleanup may inspect it after an error status.
            code.Line("if (result == null) throw new ArgumentNullException(nameof(result));");
            code.Line("*result = default;");
            if (method.Result.IsBuffer)
            {
                code.Line("if (resultLength == null) throw new ArgumentNullException(nameof(resultLength));");
                code.Line("*resultLength = 0;");
            }
        }
    }

    private void EmitRelease(ExportClass cls)
    {
        code.Line(Attribute(cls.Prefix + "_release"));
        using (code.ScopeStatement($"public static int Release{exportIndex++}(SbHandle handle, SbError* error)"))
        {
            using (code.ScopeStatement("try"))
            {
                code.Line("NativeErrors.Begin(error);");
                code.Line($"ObjectHandles.Release<{cls.ManagedTypeName}>(handle);");
                code.Line("return 0;");
            }
            EmitCatch();
        }
    }

    private void EmitCatch()
    {
        using (code.ScopeStatement("catch (Exception errorValue)"))
            code.Line("return NativeErrors.Fail(errorValue, error);");
    }

    private static string Attribute(string entry) => $"[UnmanagedCallersOnly(EntryPoint = \"{entry}\", CallConvs = [typeof(CallConvCdecl)])]";

    private string Invocation(ExportMethod method, string type)
    {
        string target = method.IsStatic ? type : "instance.Value";
        string call = method.IsConstructor ? $"new {type}" : $"{target}.@{method.ManagedName}";
        call += "(" + string.Join(", ", method.Arguments.Select(ReadArgument)) + ")";

        return call;
    }

    private string ReadArgument(ExportArgument a)
    {
        string nullable = a.Type.Logical.Nullable ? "true" : "false";
        return a.Type.Kind switch
        {
            LogicalTypeKind.Scalar => a.Type.Logical.Element == LogicalElement.Bool ? $"CopiedValues.ReadBool({a.NativeName})" : a.NativeName,
            LogicalTypeKind.String => $"CopiedValues.ReadString({a.NativeName}, {a.NativeName}Length, {nullable})!",
            LogicalTypeKind.Array => $"CopiedValues.ReadArray({a.NativeName}, {a.NativeName}Length, {nullable})!",
            _ when a.Type.IsCollection =>
                $"CopiedValues.ReadCollection({a.NativeName}, {a.NativeName}Length, {collectionCodecs[a.Type]})",
            LogicalTypeKind.Tensor when a.Type.IsTensorOwner => $"{a.NativeName}Tensor",
            LogicalTypeKind.Tensor when a.Type.Logical.Access == TensorAccess.Writable => $"TensorInterop.WritableView<{a.Type.NativeTypeName}>({a.NativeName})",
            LogicalTypeKind.Tensor => $"TensorInterop.ReadOnlyView<{a.Type.NativeTypeName}>({a.NativeName})",
            _ => throw new InvalidOperationException()
        };
    }

    private void EmitCollectionCodecs()
    {
        var types = classes.SelectMany(cls => cls.Methods)
            .SelectMany(method => method.Arguments.Select(a => a.Type).Append(method.Result))
            .Where(type => type.IsCollection);

        foreach (var type in types)
        {
            string name = "CollectionCodec" + collectionCodecs.Count;
            if (collectionCodecs.TryAdd(type, name))
                code.Line($"private static readonly CopiedValueCodec<{type.AnnotatedTypeName}> {name} = {ValueCodec(type)};");
        }
    }

    private static string ValueCodec(BindingType type)
    {
        string nullable = type.Logical.Nullable ? "true" : "false";
        string codec = type.Kind switch
        {
            LogicalTypeKind.Scalar => $"CollectionCodecs.Scalar<{type.ManagedTypeName}>()",
            LogicalTypeKind.String => $"CollectionCodecs.String({nullable})",
            _ when type.IsCollection => CollectionCodec(type, nullable),
            _ => throw new InvalidOperationException()
        };
        return type.Logical.Nullable ? $"CollectionCodecs.Nullable({codec})" : codec;
    }

    private static string CollectionCodec(BindingType type, string nullable)
    {
        var item = type.Item!;
        string managed = type.ManagedTypeName;
        string construct = type.Construction switch
        {
            CollectionConstruction.ReuseItems => "items",
            CollectionConstruction.FromItems => $"new {managed}(items)",
            CollectionConstruction.HashSet => $"new global::System.Collections.Generic.HashSet<{item.AnnotatedTypeName}>(items)",
            CollectionConstruction.Stack => $"new {managed}(global::System.Linq.Enumerable.Reverse(items))",
            _ => throw new InvalidOperationException()
        };

        if (type.Key is { } key)
            return $"CollectionCodecs.Dictionary<{managed}, {key.ManagedTypeName}, {item.AnnotatedTypeName}>" +
                $"({ValueCodec(key)}, {ValueCodec(item)}, static items => {construct}, {nullable})";

        return $"CollectionCodecs.Sequence<{managed}, {item.AnnotatedTypeName}>" +
            $"({ValueCodec(item)}, static items => {construct}, {nullable})";
    }
}
