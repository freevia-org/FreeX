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
            if (minimum == 0 || size < minimum || !HasSupportedParameters(type, bytes.Slice(offset, (int)size)))
                return null;
            offset += (int)size;
        }

        return null;
    }

    // The permissive player approximates or skips some parameters of otherwise known records.
    // Strict previews must reject those records rather than silently omit text or paint a
    // patterned brush / destination-dependent raster operation as a solid source copy.
    private static bool HasSupportedParameters(uint type, ReadOnlySpan<byte> record)
    {
        switch (type)
        {
            case 39: // CREATEBRUSHINDIRECT: BS_SOLID or BS_NULL only.
                return ReadRecordUInt32(record, 12) is 0 or 1;
            case 38: // CREATEPEN: solid or null; dash styles are not replayed.
                return (ReadRecordUInt32(record, 12) & 0xF) is 0 or 5;
            case 95: // EXTCREATEPEN: solid/null pen with solid/null brush.
                return (ReadRecordUInt32(record, 28) & 0xF) is 0 or 5
                    && ReadRecordUInt32(record, 36) is 0 or 1;
            case 83:
            case 84: // EXTTEXTOUT: ETO_OPAQUE is supported; clipping, glyph IDs and PDY are not.
                return (ReadRecordUInt32(record, 52) & ~2u) == 0;
            case 76:
            case 77: // BITBLT / STRETCHBLT: only source copy or supported solid fills.
                var rop = ReadRecordUInt32(record, 40);
                return ReadRecordUInt32(record, 88) == 0
                    ? rop is 0x00F00021 or 0x00000042 or 0x00FF0062
                    : rop == 0x00CC0020;
            case 81: // STRETCHDIBITS
                return ReadRecordUInt32(record, 68) == 0x00CC0020;
            case 114: // ALPHABLEND: AC_SRC_OVER, zero flags, optional AC_SRC_ALPHA.
                var blend = ReadRecordUInt32(record, 40);
                return (blend & 0xFF00FFFFu) is 0 or 0x01000000u;
            default:
                return true;
        }
    }

    private static uint ReadRecordUInt32(ReadOnlySpan<byte> bytes, int offset) =>
        BinaryPrimitives.ReadUInt32LittleEndian(bytes[offset..]);
}
