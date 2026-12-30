using System.Buffers.Binary;

namespace Free.Shared.Metafiles;

public static partial class EmfParser
{
    /// <summary>
    /// Rejects malformed record envelopes and record types the player does not handle.
    /// The player still approximates some supported GDI parameters and font metrics.
    /// </summary>
    public static MetafileDrawing? TryParseSupportedRecords(byte[]? data)
    {
        if (data is null || !IsEmf(data))
            return null;

        var bytes = data.AsSpan();
        var headerSize = ReadRecordUInt32(bytes, 4);
        var totalSize = ReadRecordUInt32(bytes, 48);
        var expectedRecords = ReadRecordUInt32(bytes, 52);
        if (headerSize < 88 || (headerSize & 3) != 0 || headerSize > totalSize
            || totalSize != bytes.Length || expectedRecords < 2)
            return null;

        var offset = (int)headerSize;
        var count = 1u; // EMR_HEADER
        while (offset <= bytes.Length - 8 && count < MaxRecords)
        {
            var type = ReadRecordUInt32(bytes, offset);
            var size = ReadRecordUInt32(bytes, offset + 4);
            if (size < 8 || (size & 3) != 0 || size > bytes.Length - offset)
                return null;
            count++;
            if (type == 14) // EMR_EOF
                return size >= 20 && offset + size == bytes.Length && count == expectedRecords
                    ? TryParse(data) : null;

            var minimum = type switch
            {
                2 or 3 or 4 or 5 or 6 or 85 or 86 or 87 or 88 or 89 => 28,
                7 or 8 or 90 or 91 => 32,
                9 or 10 or 11 or 12 or 27 or 54 => 16,
                17 or 18 or 19 or 22 or 24 or 25 or 34 or 37 or 40 => 12,
                33 or 59 or 60 or 61 or 68 => 8,
                35 => 32,
                36 => 36,
                38 => 28,
                39 => 24,
                42 or 43 or 62 or 63 or 64 => 24,
                44 => 32,
                76 or 77 => 100,
                80 => 76,
                81 => 80,
                82 => 104,
                83 or 84 => 76,
                95 => 44,
                114 => 108,
                _ => 0
            };
            if (minimum == 0 || size < minimum)
                return null;
            offset += (int)size;
        }

        return null;
    }

    private static uint ReadRecordUInt32(ReadOnlySpan<byte> bytes, int offset) =>
        BinaryPrimitives.ReadUInt32LittleEndian(bytes[offset..]);
}
