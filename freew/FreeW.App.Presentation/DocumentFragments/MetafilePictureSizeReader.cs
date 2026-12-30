using System.Buffers.Binary;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.DocumentFragments;

/// <summary>Reads physical extents from placeable WMF and EMF headers without decoding drawing records.</summary>
public static class MetafilePictureSizeReader
{
    // Picture import interprets pixel dimensions at 96 DPI, regardless of source device DPI.
    private const int ReferenceDpi = 96;

    public static bool TryRead(ImageFormat format, ReadOnlySpan<byte> bytes, out FreeWPictureDecoderFacts facts)
    {
        facts = FreeWPictureDecoderFacts.Unavailable;
        return format switch
        {
            ImageFormat.Wmf => TryReadPlaceableWmf(bytes, out facts),
            ImageFormat.Emf => TryReadEmf(bytes, out facts),
            _ => false
        };
    }

    private static bool TryReadPlaceableWmf(ReadOnlySpan<byte> bytes, out FreeWPictureDecoderFacts facts)
    {
        facts = FreeWPictureDecoderFacts.Unavailable;
        // A placeable header precedes the standard 18-byte WMF header. Plain WMFs
        // do not carry a reliable physical extent.
        if (bytes.Length < 40 || U32(bytes, 0) != 0x9AC6CDD7)
            return false;
        ushort checksum = 0;
        for (var offset = 0; offset < 20; offset += 2)
            checksum ^= U16(bytes, offset);
        if (checksum != U16(bytes, 20) || U16(bytes, 22) is not (1 or 2)
            || U16(bytes, 24) != 9 || U16(bytes, 26) is not (0x100 or 0x300))
            return false;
        var declaredBytes = (long)U32(bytes, 28) * 2;
        if (declaredBytes < 18 || declaredBytes > bytes.Length - 22)
            return false;

        var width = (long)I16(bytes, 10) - I16(bytes, 6);
        var height = (long)I16(bytes, 12) - I16(bytes, 8);
        return TryPhysicalSize(width, height, U16(bytes, 14), out facts);
    }

    private static bool TryReadEmf(ReadOnlySpan<byte> bytes, out FreeWPictureDecoderFacts facts)
    {
        facts = FreeWPictureDecoderFacts.Unavailable;
        // EMR_HEADER contains the physical frame in 0.01 mm at offsets 24..39.
        if (bytes.Length < 88 || U32(bytes, 0) != 1 || U32(bytes, 40) != 0x464D4520)
            return false;
        var headerSize = U32(bytes, 4);
        var totalSize = U32(bytes, 48);
        if (headerSize < 88 || (headerSize & 3) != 0 || headerSize > totalSize || totalSize > bytes.Length)
            return false;
        var width = (long)I32(bytes, 32) - I32(bytes, 24);
        var height = (long)I32(bytes, 36) - I32(bytes, 28);
        return TryPhysicalSize(width, height, 2540, out facts);
    }

    private static bool TryPhysicalSize(long width, long height, int unitsPerInch, out FreeWPictureDecoderFacts facts)
    {
        facts = FreeWPictureDecoderFacts.Unavailable;
        if (width <= 0 || height <= 0 || width > int.MaxValue || height > int.MaxValue || unitsPerInch <= 0)
            return false;
        var pixelWidth = Math.Round(width * (double)ReferenceDpi / unitsPerInch, MidpointRounding.AwayFromZero);
        var pixelHeight = Math.Round(height * (double)ReferenceDpi / unitsPerInch, MidpointRounding.AwayFromZero);
        if (pixelWidth < 1 || pixelHeight < 1 || pixelWidth > int.MaxValue || pixelHeight > int.MaxValue)
            return false;
        facts = new FreeWPictureDecoderFacts((int)pixelWidth, (int)pixelHeight, ReferenceDpi, ReferenceDpi);
        return true;
    }

    private static ushort U16(ReadOnlySpan<byte> bytes, int offset) =>
        BinaryPrimitives.ReadUInt16LittleEndian(bytes[offset..]);
    private static short I16(ReadOnlySpan<byte> bytes, int offset) =>
        BinaryPrimitives.ReadInt16LittleEndian(bytes[offset..]);
    private static uint U32(ReadOnlySpan<byte> bytes, int offset) =>
        BinaryPrimitives.ReadUInt32LittleEndian(bytes[offset..]);
    private static int I32(ReadOnlySpan<byte> bytes, int offset) =>
        BinaryPrimitives.ReadInt32LittleEndian(bytes[offset..]);
}
