using System.Buffers;
using System.Text;

namespace SharpBind.Interop;

// Wire layout: [UTF-8 byte count][UTF-8 bytes], or [-1] for an allowed null.
internal sealed class StringCodec(bool allowsNull) : CopiedValueCodec<string>
{
    private static readonly UTF8Encoding Utf8 = new(false, true);

    internal override string Read(ref CollectionReader reader)
    {
        int byteCount = reader.ReadCount(allowsNull);
        if (byteCount == -1)
        {
            return null!;
        }
        return Utf8.GetString(reader.ReadBytes(byteCount));
    }

    internal override void Write(ArrayBufferWriter<byte> writer, string value)
    {
        if (writer.TryWriteNull(value, allowsNull))
        {
            return;
        }

        int byteCount = Utf8.GetByteCount(value);
        writer.WriteCount(byteCount);
        Utf8.GetBytes(value.AsSpan(), writer.GetSpan(byteCount));
        writer.Advance(byteCount);
    }

    internal override void SkipItems(ref CollectionReader reader, int itemCount)
    {
        for (int i = 0; i < itemCount; i++)
        {
            int byteCount = reader.ReadCount(allowsNull);
            if (byteCount != -1)
            {
                reader.ReadBytes(byteCount);
            }
        }
    }
}
