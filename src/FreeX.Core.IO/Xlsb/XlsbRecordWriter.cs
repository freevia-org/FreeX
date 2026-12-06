using System.Buffers.Binary;
using System.Text;

namespace FreeX.Core.IO.Xlsb;

/// <summary>
/// Writes BIFF12 records ([MS-XLSB] 2.1.4): a record type and a record size, each stored as a
/// little-endian base-128 varint (type up to 2 bytes, size up to 4 bytes), followed by the payload.
/// Payloads are built with <see cref="XlsbRecordBuilder"/>.
/// </summary>
internal sealed class XlsbRecordWriter
{
    private readonly Stream _stream;

    public XlsbRecordWriter(Stream stream) => _stream = stream;

    public void Write(int recordType) => Write(recordType, ReadOnlySpan<byte>.Empty);

    public void Write(int recordType, XlsbRecordBuilder payload) => Write(recordType, payload.AsSpan());

    public void Write(int recordType, ReadOnlySpan<byte> payload)
    {
        if (recordType < 0 || recordType > 0x3FFF)
            throw new ArgumentOutOfRangeException(nameof(recordType));

        // Record type: 7 bits per byte, high bit = more bytes follow.
        if (recordType < 0x80)
        {
            _stream.WriteByte((byte)recordType);
        }
        else
        {
            _stream.WriteByte((byte)((recordType & 0x7F) | 0x80));
            _stream.WriteByte((byte)(recordType >> 7));
        }

        var size = payload.Length;
        if (size > 0x0FFFFFFF)
            throw new InvalidOperationException("BIFF12 record is too large.");
        do
        {
            var b = (byte)(size & 0x7F);
            size >>= 7;
            if (size != 0)
                b |= 0x80;
            _stream.WriteByte(b);
        }
        while (size != 0);

        _stream.Write(payload);
    }
}

/// <summary>Little-endian builder for one BIFF12 record payload.</summary>
internal sealed class XlsbRecordBuilder
{
    private byte[] _buffer = new byte[64];
    private int _length;

    public int Length => _length;

    public ReadOnlySpan<byte> AsSpan() => _buffer.AsSpan(0, _length);

    public byte[] ToArray() => AsSpan().ToArray();

    public XlsbRecordBuilder Clear()
    {
        _length = 0;
        return this;
    }

    private Span<byte> Reserve(int count)
    {
        if (_length + count > _buffer.Length)
            Array.Resize(ref _buffer, Math.Max(_buffer.Length * 2, _length + count));
        var span = _buffer.AsSpan(_length, count);
        _length += count;
        return span;
    }

    public void SetU8(int offset, int value) => _buffer[offset] = unchecked((byte)value);

    public void SetU16(int offset, int value) =>
        BinaryPrimitives.WriteUInt16LittleEndian(_buffer.AsSpan(offset, 2), unchecked((ushort)value));

    public void SetI32(int offset, int value) =>
        BinaryPrimitives.WriteInt32LittleEndian(_buffer.AsSpan(offset, 4), value);

    public XlsbRecordBuilder U8(int value)
    {
        Reserve(1)[0] = unchecked((byte)value);
        return this;
    }

    public XlsbRecordBuilder U16(int value)
    {
        BinaryPrimitives.WriteUInt16LittleEndian(Reserve(2), unchecked((ushort)value));
        return this;
    }

    public XlsbRecordBuilder I32(int value)
    {
        BinaryPrimitives.WriteInt32LittleEndian(Reserve(4), value);
        return this;
    }

    public XlsbRecordBuilder U32(uint value)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(Reserve(4), value);
        return this;
    }

    public XlsbRecordBuilder F64(double value)
    {
        BinaryPrimitives.WriteDoubleLittleEndian(Reserve(8), value);
        return this;
    }

    public XlsbRecordBuilder Bytes(ReadOnlySpan<byte> bytes)
    {
        bytes.CopyTo(Reserve(bytes.Length));
        return this;
    }

    public XlsbRecordBuilder Zeros(int count)
    {
        Reserve(count).Clear();
        return this;
    }

    /// <summary>XLWideString: 32-bit character count followed by UTF-16LE characters.</summary>
    public XlsbRecordBuilder WideString(string? value)
    {
        value ??= string.Empty;
        I32(value.Length);
        Encoding.Unicode.GetBytes(value, Reserve(value.Length * 2));
        return this;
    }

    /// <summary>XLNullableWideString: like <see cref="WideString"/>, with 0xFFFFFFFF for null.</summary>
    public XlsbRecordBuilder NullableWideString(string? value)
    {
        if (value is null)
            return U32(0xFFFFFFFF);
        return WideString(value);
    }

    /// <summary>A string with a 16-bit character count, as used inside formula tokens.</summary>
    public XlsbRecordBuilder ShortString(string value)
    {
        U16(value.Length);
        Encoding.Unicode.GetBytes(value, Reserve(value.Length * 2));
        return this;
    }

    /// <summary>RfX: first row, last row, first column, last column (all 0-based int32).</summary>
    public XlsbRecordBuilder Range(int firstRow, int lastRow, int firstColumn, int lastColumn) =>
        I32(firstRow).I32(lastRow).I32(firstColumn).I32(lastColumn);

    public XlsbRecordBuilder Range(XlsbCellRange range) =>
        Range(range.FirstRow, range.LastRow, range.FirstColumn, range.LastColumn);

    public XlsbRecordBuilder RangeList(IReadOnlyList<XlsbCellRange> ranges)
    {
        I32(ranges.Count);
        foreach (var range in ranges)
            Range(range);
        return this;
    }
}
