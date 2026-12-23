using System.Buffers;
using System.Buffers.Binary;

namespace SharpBind.Interop;

// Shared framing only. Individual codecs own the contents after a count or length.
internal static class CollectionWriterExtensions
{
    internal static void WriteCount(this ArrayBufferWriter<byte> writer, long count)
    {
        BinaryPrimitives.WriteInt64LittleEndian(writer.GetSpan(sizeof(long)), count);
        writer.Advance(sizeof(long));
    }

    internal static bool TryWriteNull<T>(this ArrayBufferWriter<byte> writer, T? value, bool allowsNull)
        where T : class
    {
        if (value is not null)
        {
            return false;
        }
        if (!allowsNull)
        {
            throw new InvalidOperationException("Managed result violates the non-null contract.");
        }

        writer.WriteCount(-1);
        return true;
    }
}
