namespace SharpBind;

/// <summary>Checked shape, stride, and logical-index calculations independent of native descriptors.</summary>
internal static class TensorLayout
{
    internal static unsafe T* ContiguousAddress<T>(T* data, long index, long count) where T : unmanaged
    {
        if ((ulong)index >= (ulong)count) throw new IndexOutOfRangeException();
        return data + index;
    }

    internal static unsafe T ReadStrided<T>(T* data, long index, long count,
        ReadOnlySpan<long> shape, ReadOnlySpan<long> strides) where T : unmanaged
    {
        if ((ulong)index >= (ulong)count) throw new IndexOutOfRangeException();

        long offset = 0;
        // Decode a row-major logical index from the innermost axis outward. Strides are
        // signed byte distances, so reversed and broadcast axes need no special case.
        for (int i = shape.Length - 1; i >= 0; i--)
        {
            offset = checked(offset + index % shape[i] * strides[i]);
            index /= shape[i];
        }
        return *(T*)((byte*)data + checked((nint)offset));
    }

    internal static bool IsContiguous(ReadOnlySpan<long> shape, ReadOnlySpan<long> strides, int itemsize, long length)
    {
        // Empty tensors touch no storage; singleton axes never advance an address.
        if (length == 0) return true;

        long expected = itemsize;
        for (int i = shape.Length - 1; i >= 0; i--)
        {
            if (shape[i] > 1 && strides[i] != expected)
                return false;
            expected = checked(expected * shape[i]);
        }
        return true;
    }
}
