using System.Reflection;
using System.Text.Json;
using SharpBind.Generator;
using SharpBind.Interop;

namespace SharpBind.Tests;

[TestClass]
public unsafe class CollectionTests
{
    [DataTestMethod]
    [DataRow(typeof(List<int>), "list")]
    [DataRow(typeof(IReadOnlyList<string>), "list")]
    [DataRow(typeof(IEnumerable<bool>), "list")]
    [DataRow(typeof(Queue<double>), "list")]
    [DataRow(typeof(Stack<uint>), "list")]
    [DataRow(typeof(HashSet<string>), "set")]
    [DataRow(typeof(IReadOnlySet<int>), "set")]
    [DataRow(typeof(Dictionary<string, int>), "dictionary")]
    [DataRow(typeof(IReadOnlyDictionary<int, List<bool>>), "dictionary")]
    public void CollectionsHaveCopiedByteBufferRepresentations(Type managed, string kind)
    {
        var type = TypeMapping.Map(managed, isResult: true);
        Assert.AreEqual(kind, BindingJson.EnumName(type.Kind));
        Assert.IsTrue(type.IsBuffer);
        Assert.AreEqual("byte", type.NativeTypeName);
        Assert.AreEqual("uint8_t", type.CTypeName);
        Assert.IsNotNull(type.Item);
    }

    [DataTestMethod]
    [DataRow(typeof(List<decimal>))]
    [DataRow(typeof(List<object>))]
    [DataRow(typeof(List<int[]>))]
    [DataRow(typeof(List<Tensor<double>>))]
    [DataRow(typeof(HashSet<List<int>>))]
    [DataRow(typeof(Dictionary<List<int>, int>))]
    [DataRow(typeof(System.Collections.ArrayList))]
    public void UnsupportedElementsAndUnhashableKeysFailDuringDiscovery(Type type)
    {
        Assert.ThrowsException<NotSupportedException>(() => TypeMapping.Map(type, isResult: false));
        Assert.ThrowsException<NotSupportedException>(() => TypeMapping.Map(type, isResult: true));
    }

    [TestMethod]
    public void SetBindingsShareALogicalShapeAcrossManagedImplementations()
    {
        var sorted = TypeMapping.Map(typeof(SortedSet<int>), isResult: false);
        var readOnly = TypeMapping.Map(typeof(IReadOnlySet<int>), isResult: false);

        Assert.AreEqual(sorted.Logical, readOnly.Logical);
        Assert.AreEqual(LogicalTypeKind.Set, sorted.Logical.Kind);
        Assert.AreEqual(LogicalElement.Int32, sorted.Logical.Item!.Element);
        Assert.AreNotEqual(sorted.ManagedTypeName, readOnly.ManagedTypeName);
        Assert.AreNotEqual(sorted.Construction, readOnly.Construction);
    }

    [TestMethod]
    public void NestedSchemaAndPythonAnnotationsPreserveNullability()
    {
        var method = typeof(Fixture.Collections).GetMethod(nameof(Fixture.Collections.Nested))!;
        var info = new NullabilityInfoContext().Create(method.ReturnParameter);
        var type = TypeMapping.Map(info, isResult: true);
        Assert.AreEqual("dict[str, list[int] | None] | None", PythonTypes.TypeSignatures(type.Logical, true));
        Assert.IsFalse(type.Key!.Logical.Nullable);
        Assert.IsTrue(type.Item!.Logical.Nullable);
        Assert.AreSame(type.Key.Logical, type.Logical.Key);
        Assert.AreSame(type.Item.Logical, type.Logical.Item);
        Assert.AreSame(type.Item.Item!.Logical, type.Logical.Item!.Item);

        var classes = ContractReader.Read(typeof(Fixture.Collections).Assembly, "Fixture", strictDocs: true);
        using var schema = JsonDocument.Parse(BindingSchema.Serialize(classes, "Native", "fixture"));
        var nested = schema.RootElement.GetProperty("classes").EnumerateArray()
            .Single(cls => cls.GetProperty("name").GetString() == "Collections")
            .GetProperty("methods").EnumerateArray()
            .Single(m => m.GetProperty("name").GetString() == "nested").GetProperty("result");
        Assert.IsTrue(nested.GetProperty("nullable").GetBoolean());
        Assert.AreEqual("list", nested.GetProperty("item").GetProperty("kind").GetString());
        Assert.IsTrue(nested.GetProperty("item").GetProperty("nullable").GetBoolean());
        Assert.AreEqual("int32", nested.GetProperty("item").GetProperty("item").GetProperty("dtype").GetString());
    }

    [TestMethod]
    public void CollectionParametersRespectInputNullabilityAndDefaults()
    {
        var classes = ContractReader.Read(typeof(Fixture.Collections).Assembly, "Fixture", strictDocs: true);
        var methods = classes.Single(cls => cls.Name == "Collections").Methods;
        var optional = methods.Single(m => m.Name == "allow_null_input");
        var required = methods.Single(m => m.Name == "disallow_null_input");
        Assert.IsTrue(optional.Arguments[0].Type.Logical.Nullable);
        Assert.IsTrue(optional.Arguments[0].Optional);
        Assert.IsFalse(optional.Result.Logical.Nullable);
        Assert.IsFalse(required.Arguments[0].Type.Logical.Nullable);
        Assert.IsTrue(required.Result.Logical.Nullable);
    }

    [TestMethod]
    public void CopiedCodecResultsOwnIndependentNativeBuffers()
    {
        var copies = new CopiedValues();
        var codec = CollectionCodecs.Sequence<List<int>, int>(CollectionCodecs.Scalar<int>(), static items => new(items), false);
        byte* first = null, second = null;
        long firstLength = 0, secondLength = 0;
        var source = new List<int> { 1, 2 };
        copies.WriteCollection(source, &first, &firstLength, codec);
        try
        {
            source[0] = 99;
            copies.WriteCollection(source, &second, &secondLength, codec);
            var result = copies.ReadCollection(first, firstLength, codec);
            CollectionAssert.AreEqual(new[] { 1, 2 }, result);
            CollectionAssert.AreEqual(new[] { 99, 2 }, copies.ReadCollection(second, secondLength, codec));
            result[0] = -1;
            CollectionAssert.AreEqual(new[] { 1, 2 }, copies.ReadCollection(first, firstLength, codec));
        }
        finally
        {
            copies.Free(first);
            copies.Free(second);
        }
    }

    [TestMethod]
    public void PrimitiveCodecChecksByteLengthsAndBooleanRepresentation()
    {
        var integers = CollectionCodecs.Sequence<List<long>, long>(CollectionCodecs.Scalar<long>(), static items => new(items), false);
        var booleans = CollectionCodecs.Sequence<List<bool>, bool>(CollectionCodecs.Scalar<bool>(), static items => new(items), false);
        byte[] truncated = [1, 0, 0, 0, 0, 0, 0, 0, 42];
        byte[] invalidBoolean = [1, 0, 0, 0, 0, 0, 0, 0, 2];
        AssertInvalid(truncated, integers);
        AssertInvalid(invalidBoolean, booleans);
    }

    [TestMethod]
    public void ScalarSequenceHonorsTheEnumeratorOfADerivedList()
    {
        var copies = new CopiedValues();
        var codec = CollectionCodecs.Sequence<IEnumerable<int>, int>(
            CollectionCodecs.Scalar<int>(), static items => items, false);
        IEnumerable<int> source = new ReversedList { 1, 2, 3 };
        byte* buffer = null;
        long length = 0;
        try
        {
            copies.WriteCollection(source, &buffer, &length, codec);
            CollectionAssert.AreEqual(new[] { 3, 2, 1 }, copies.ReadCollection(buffer, length, codec).ToArray());
        }
        finally
        {
            copies.Free(buffer);
        }
    }

    private sealed class ReversedList : List<int>, IEnumerable<int>
    {
        IEnumerator<int> IEnumerable<int>.GetEnumerator()
        {
            for (int i = Count - 1; i >= 0; i--) yield return this[i];
        }
    }

    [TestMethod]
    public void LargeScalarListsAvoidFullSizeIntermediateCopies()
    {
        const int count = 32768;
        var source = Enumerable.Range(0, count).ToList();
        var codec = CollectionCodecs.Sequence<List<int>, int>(CollectionCodecs.Scalar<int>(), static items => items, false);
        var copies = new CopiedValues();
        byte* buffer = null;
        long length = 0;
        // Warm the codec and allocation registry before measuring this thread.
        copies.WriteCollection(source, &buffer, &length, codec);
        copies.ReadCollection(buffer, length, codec);
        copies.Free(buffer);
        buffer = null;
        try
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            copies.WriteCollection(source, &buffer, &length, codec);
            long encodedBytes = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.IsTrue(encodedBytes < count * sizeof(int) * 1.5,
                $"Encoding allocated {encodedBytes} bytes for {count * sizeof(int)} bytes of items.");

            before = GC.GetAllocatedBytesForCurrentThread();
            var decoded = copies.ReadCollection(buffer, length, codec);
            long decodedBytes = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.IsTrue(decodedBytes < count * sizeof(int) * 1.5,
                $"Decoding allocated {decodedBytes} bytes for {count * sizeof(int)} bytes of items.");
            CollectionAssert.AreEqual(source, decoded);
        }
        finally
        {
            copies.Free(buffer);
        }
    }

    [TestMethod]
    public void NullableAnnotationsReuseTheUnderlyingCodec()
    {
        var codec = CollectionCodecs.String(nullable: true);
        Assert.AreSame<object>(codec, CollectionCodecs.Nullable(codec));
    }

    private static void AssertInvalid<T>(byte[] bytes, CopiedValueCodec<T> codec)
    {
        fixed (byte* data = bytes)
        {
            nint address = (nint)data;
            Assert.ThrowsException<ArgumentException>(() => new CopiedValues().ReadCollection((byte*)address, bytes.Length, codec));
        }
    }
}
