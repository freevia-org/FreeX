using System.Buffers.Binary;
using System.Text;

namespace FreeX.Core.IO.Xlsb;

/// <summary>One BIFF12 record: its type and payload.</summary>
internal readonly record struct XlsbRecord(int Type, ReadOnlyMemory<byte> Data);

/// <summary>Splits a BIFF12 part into records ([MS-XLSB] 2.1.4).</summary>
internal static class XlsbRecordReader
{
    public static IEnumerable<XlsbRecord> ReadAll(byte[] bytes)
    {
        var position = 0;
        while (position < bytes.Length)
        {
            int type = bytes[position++];
            if ((type & 0x80) != 0)
            {
                if (position >= bytes.Length)
                    throw new InvalidDataException("Truncated BIFF12 record type.");
                type = (type & 0x7F) | ((bytes[position++] & 0x7F) << 7);
            }

            var size = 0;
            for (var shift = 0; ; shift += 7)
            {
                if (position >= bytes.Length || shift > 21)
                    throw new InvalidDataException("Truncated BIFF12 record size.");
                var b = bytes[position++];
                size |= (b & 0x7F) << shift;
                if ((b & 0x80) == 0)
                    break;
            }

            if (size < 0 || position + size > bytes.Length)
                throw new InvalidDataException("BIFF12 record extends past the end of the part.");

            yield return new XlsbRecord(type, new ReadOnlyMemory<byte>(bytes, position, size));
            position += size;
        }
    }
}

/// <summary>Little-endian cursor over one record payload. Reads past the end return zero/empty.</summary>
internal sealed class XlsbPayloadReader
{
    private readonly ReadOnlyMemory<byte> _data;
    private int _position;

    public XlsbPayloadReader(ReadOnlyMemory<byte> data) => _data = data;

    public int Position
    {
        get => _position;
        set => _position = value;
    }

    public int Remaining => Math.Max(0, _data.Length - _position);

    public bool AtEnd => _position >= _data.Length;

    private ReadOnlySpan<byte> Take(int count)
    {
        if (count < 0 || _position + count > _data.Length)
            throw new InvalidDataException("BIFF12 record is shorter than its layout requires.");
        var span = _data.Span.Slice(_position, count);
        _position += count;
        return span;
    }

    public byte U8() => Take(1)[0];

    public ushort U16() => BinaryPrimitives.ReadUInt16LittleEndian(Take(2));

    /// <summary>The next U16, without moving past it.</summary>
    public ushort PeekU16()
    {
        var value = U16();
        _position -= 2;
        return value;
    }

    public short I16() => BinaryPrimitives.ReadInt16LittleEndian(Take(2));

    public int I32() => BinaryPrimitives.ReadInt32LittleEndian(Take(4));

    public uint U32() => BinaryPrimitives.ReadUInt32LittleEndian(Take(4));

    public double F64() => BinaryPrimitives.ReadDoubleLittleEndian(Take(8));

    public ReadOnlySpan<byte> Bytes(int count) => Take(count);

    public void Skip(int count) => Take(count);

    public string WideString()
    {
        var count = I32();
        if (count <= 0)
            return string.Empty;
        return Encoding.Unicode.GetString(Take(checked(count * 2)));
    }

    public string? NullableWideString()
    {
        var count = U32();
        if (count == 0xFFFFFFFF)
            return null;
        if (count == 0)
            return string.Empty;
        return Encoding.Unicode.GetString(Take(checked((int)count * 2)));
    }

    public string ShortString()
    {
        var count = U16();
        return count == 0 ? string.Empty : Encoding.Unicode.GetString(Take(count * 2));
    }

    public XlsbCellRange Range() => new(I32(), I32(), I32(), I32());

    public List<XlsbCellRange> RangeList()
    {
        var count = I32();
        var ranges = new List<XlsbCellRange>(Math.Clamp(count, 0, 1024));
        for (var i = 0; i < count; i++)
            ranges.Add(Range());
        return ranges;
    }
}
