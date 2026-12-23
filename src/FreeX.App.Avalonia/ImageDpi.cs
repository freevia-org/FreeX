using System.Buffers.Binary;
using Avalonia;

namespace FreeX.App.Avalonia;

/// <summary>Reads physical image density from source bytes, which Skia's bitmap decoder does not retain.</summary>
internal static class ImageDpi
{
    private const double DefaultDpi = 96;

    public static Size GetLogicalSize(ReadOnlySpan<byte> imageBytes, int pixelWidth, int pixelHeight)
    {
        var (dpiX, dpiY) = GetDpi(imageBytes);
        return new Size(Math.Max(0, pixelWidth) * DefaultDpi / dpiX, Math.Max(0, pixelHeight) * DefaultDpi / dpiY);
    }

    public static (double X, double Y) GetDpi(
        ReadOnlySpan<byte> bytes, double fallbackX = DefaultDpi, double fallbackY = DefaultDpi)
    {
        var fallback = (NormalizeDpi(fallbackX), NormalizeDpi(fallbackY));
        ReadOnlySpan<byte> pngSignature = [137, 80, 78, 71, 13, 10, 26, 10];
        if (bytes.StartsWith(pngSignature))
            return ReadPngDpi(bytes[8..], fallback);
        if (bytes.Length >= 2 && bytes[0] == 0xff && bytes[1] == 0xd8)
            return ReadJpegDpi(bytes[2..], fallback);
        return fallback;
    }

    // Reject implausible densities independently for each axis.
    private static double NormalizeDpi(double dpi) =>
        double.IsFinite(dpi) && dpi is >= 1 and <= 12000 ? dpi : DefaultDpi;

    private static (double X, double Y) ReadPngDpi(ReadOnlySpan<byte> chunks, (double X, double Y) fallback)
    {
        while (chunks.Length >= 12)
        {
            var length = BinaryPrimitives.ReadUInt32BigEndian(chunks);
            if (length > (uint)(chunks.Length - 12))
                break;
            var count = (int)length;
            var type = chunks.Slice(4, 4);
            var data = chunks.Slice(8, count);
            if (type.SequenceEqual("pHYs"u8) && count == 9 && data[8] == 1)
            {
                var x = BinaryPrimitives.ReadUInt32BigEndian(data);
                var y = BinaryPrimitives.ReadUInt32BigEndian(data[4..]);
                // PNG stores pixels per metre. One inch is exactly 0.0254 metres.
                return (NormalizeDpi(x * 0.0254), NormalizeDpi(y * 0.0254));
            }
            // pHYs must precede IDAT.
            if (type.SequenceEqual("IDAT"u8) || type.SequenceEqual("IEND"u8))
                break;
            chunks = chunks[(count + 12)..];
        }
        return fallback;
    }

    private static (double X, double Y) ReadJpegDpi(ReadOnlySpan<byte> segments, (double X, double Y) fallback)
    {
        while (segments.Length >= 2 && segments[0] == 0xff)
        {
            var markerOffset = 1;
            while (markerOffset < segments.Length && segments[markerOffset] == 0xff)
                markerOffset++;
            if (markerOffset >= segments.Length)
                break;
            var marker = segments[markerOffset];
            segments = segments[(markerOffset + 1)..];
            if (marker is 0xda or 0xd9 or 0x00) // Scan data, end of image, or invalid marker.
                break;
            if (marker is 0x01 or >= 0xd0 and <= 0xd7) // Standalone markers have no length.
                continue;
            if (segments.Length < 2)
                break;
            var length = BinaryPrimitives.ReadUInt16BigEndian(segments);
            if (length < 2 || length > segments.Length)
                break;
            var data = segments.Slice(2, length - 2);
            if (marker == 0xe0 && data.Length >= 14 && data[..5].SequenceEqual("JFIF\0"u8))
            {
                var unit = data[7];
                var x = BinaryPrimitives.ReadUInt16BigEndian(data[8..]);
                var y = BinaryPrimitives.ReadUInt16BigEndian(data[10..]);
                if (unit is 1 or 2)
                {
                    var factor = unit == 1 ? 1.0 : 2.54;
                    return (NormalizeDpi(x * factor), NormalizeDpi(y * factor));
                }
            }
            segments = segments[length..];
        }
        return fallback;
    }
}
