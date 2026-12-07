using System.Buffers.Binary;

namespace FreeX.App.Presentation.Drawing.Metafile;

/// <summary>
/// Decodes a device-independent bitmap (a BITMAPINFO header plus its pixel bits, as embedded in EMF
/// and BMP data) into top-down BGRA pixels. Handles uncompressed 1/4/8/16/24/32-bit DIBs, BI_BITFIELDS
/// and RLE4/RLE8; JPEG/PNG-compressed DIBs are handed back as their encoded stream.
/// </summary>
public static class DibDecoder
{
    private const uint BiRgb = 0, BiRle8 = 1, BiRle4 = 2, BiBitfields = 3, BiJpeg = 4, BiPng = 5, BiAlphaBitfields = 6;

    public static bool TryDecode(
        ReadOnlySpan<byte> header,
        ReadOnlySpan<byte> bits,
        int maxPixels,
        out int width,
        out int height,
        out byte[]? pixels,
        out byte[]? encoded)
    {
        width = height = 0;
        pixels = encoded = null;
        if (header.Length < 12)
            return false;

        var headerSize = (int)BinaryPrimitives.ReadUInt32LittleEndian(header);
        int w, h, bitCount;
        uint compression = BiRgb;
        var colorsUsed = 0;
        if (headerSize == 12)
        {
            // BITMAPCOREHEADER
            w = BinaryPrimitives.ReadUInt16LittleEndian(header[4..]);
            h = BinaryPrimitives.ReadInt16LittleEndian(header[6..]);
            bitCount = BinaryPrimitives.ReadUInt16LittleEndian(header[10..]);
        }
        else
        {
            if (headerSize < 40 || header.Length < 40)
                return false;
            w = BinaryPrimitives.ReadInt32LittleEndian(header[4..]);
            h = BinaryPrimitives.ReadInt32LittleEndian(header[8..]);
            bitCount = BinaryPrimitives.ReadUInt16LittleEndian(header[14..]);
            compression = BinaryPrimitives.ReadUInt32LittleEndian(header[16..]);
            colorsUsed = (int)BinaryPrimitives.ReadUInt32LittleEndian(header[32..]);
        }

        var topDown = h < 0;
        h = Math.Abs(h);
        if (w <= 0 || h <= 0 || (long)w * h > maxPixels)
            return false;

        if (compression is BiJpeg or BiPng)
        {
            width = w;
            height = h;
            encoded = bits.ToArray();
            return true;
        }

        var paletteEntrySize = headerSize == 12 ? 3 : 4;
        var paletteOffset = headerSize;
        uint redMask = 0x00FF0000, greenMask = 0x0000FF00, blueMask = 0x000000FF, alphaMask = 0;
        var usesMasks = false;
        if (compression is BiBitfields or BiAlphaBitfields)
        {
            usesMasks = true;
            if (headerSize >= 52 && header.Length >= 52)
            {
                redMask = BinaryPrimitives.ReadUInt32LittleEndian(header[40..]);
                greenMask = BinaryPrimitives.ReadUInt32LittleEndian(header[44..]);
                blueMask = BinaryPrimitives.ReadUInt32LittleEndian(header[48..]);
                if (headerSize >= 56 && header.Length >= 56)
                    alphaMask = BinaryPrimitives.ReadUInt32LittleEndian(header[52..]);
            }
            else if (header.Length >= headerSize + 12)
            {
                redMask = BinaryPrimitives.ReadUInt32LittleEndian(header[headerSize..]);
                greenMask = BinaryPrimitives.ReadUInt32LittleEndian(header[(headerSize + 4)..]);
                blueMask = BinaryPrimitives.ReadUInt32LittleEndian(header[(headerSize + 8)..]);
                paletteOffset += 12;
            }
        }
        else if (bitCount == 16)
        {
            usesMasks = true;
            redMask = 0x7C00;
            greenMask = 0x03E0;
            blueMask = 0x001F;
        }

        var palette = Array.Empty<byte>();
        if (bitCount <= 8)
        {
            var count = colorsUsed > 0 ? Math.Min(colorsUsed, 1 << bitCount) : 1 << bitCount;
            var available = Math.Max(0, (header.Length - paletteOffset) / paletteEntrySize);
            count = Math.Min(count, available);
            palette = new byte[(1 << bitCount) * 4];
            for (var i = 0; i < count; i++)
            {
                var entry = header.Slice(paletteOffset + i * paletteEntrySize, 3);
                palette[i * 4] = entry[0];
                palette[i * 4 + 1] = entry[1];
                palette[i * 4 + 2] = entry[2];
                palette[i * 4 + 3] = 255;
            }

            // A missing 2-color palette means monochrome black/white.
            if (count == 0 && bitCount == 1)
            {
                palette[3] = 255;
                palette[4] = palette[5] = palette[6] = palette[7] = 255;
            }
        }

        var output = new byte[w * h * 4];
        if (compression is BiRle8 or BiRle4)
        {
            if (!DecodeRle(bits, w, h, compression == BiRle4, palette, output))
                return false;
            // RLE bitmaps are always stored bottom-up.
            FlipRows(output, w, h);
            width = w;
            height = h;
            pixels = output;
            return true;
        }

        if (compression is not (BiRgb or BiBitfields or BiAlphaBitfields))
            return false;
        if (bitCount is not (1 or 4 or 8 or 16 or 24 or 32))
            return false;

        var stride = ((w * bitCount + 31) / 32) * 4;
        if ((long)stride * h > bits.Length)
            h = bits.Length / stride;
        if (h <= 0)
            return false;

        var hasAlpha = false;
        for (var y = 0; y < h; y++)
        {
            var srcRow = bits.Slice(y * stride, stride);
            var dstY = topDown ? y : h - 1 - y;
            var dst = dstY * w * 4;
            for (var x = 0; x < w; x++, dst += 4)
            {
                switch (bitCount)
                {
                    case 1:
                    case 4:
                    case 8:
                    {
                        var bitPos = x * bitCount;
                        var value = (srcRow[bitPos >> 3] >> (8 - bitCount - (bitPos & 7))) & ((1 << bitCount) - 1);
                        output[dst] = palette[value * 4];
                        output[dst + 1] = palette[value * 4 + 1];
                        output[dst + 2] = palette[value * 4 + 2];
                        output[dst + 3] = 255;
                        break;
                    }
                    case 24:
                        output[dst] = srcRow[x * 3];
                        output[dst + 1] = srcRow[x * 3 + 1];
                        output[dst + 2] = srcRow[x * 3 + 2];
                        output[dst + 3] = 255;
                        break;
                    case 16:
                    {
                        var value = BinaryPrimitives.ReadUInt16LittleEndian(srcRow[(x * 2)..]);
                        output[dst] = Extract(value, blueMask);
                        output[dst + 1] = Extract(value, greenMask);
                        output[dst + 2] = Extract(value, redMask);
                        output[dst + 3] = 255;
                        break;
                    }
                    case 32:
                    {
                        var value = BinaryPrimitives.ReadUInt32LittleEndian(srcRow[(x * 4)..]);
                        if (usesMasks)
                        {
                            output[dst] = Extract(value, blueMask);
                            output[dst + 1] = Extract(value, greenMask);
                            output[dst + 2] = Extract(value, redMask);
                            output[dst + 3] = alphaMask == 0 ? (byte)255 : Extract(value, alphaMask);
                        }
                        else
                        {
                            output[dst] = (byte)value;
                            output[dst + 1] = (byte)(value >> 8);
                            output[dst + 2] = (byte)(value >> 16);
                            output[dst + 3] = (byte)(value >> 24);
                            hasAlpha |= output[dst + 3] != 0;
                        }

                        break;
                    }
                }
            }
        }

        // BI_RGB 32-bit pixels leave the fourth byte unused (usually 0); treat them as opaque unless
        // some pixel actually carries alpha.
        if (bitCount == 32 && !usesMasks && !hasAlpha)
        {
            for (var i = 3; i < output.Length; i += 4)
                output[i] = 255;
        }

        width = w;
        height = h;
        pixels = h * w * 4 == output.Length ? output : output.AsSpan(0, h * w * 4).ToArray();
        return true;
    }

    private static byte Extract(uint value, uint mask)
    {
        if (mask == 0)
            return 0;
        var shift = System.Numerics.BitOperations.TrailingZeroCount(mask);
        var max = mask >> shift;
        return (byte)(((value & mask) >> shift) * 255 / max);
    }

    private static void FlipRows(byte[] pixels, int w, int h)
    {
        var stride = w * 4;
        var tmp = new byte[stride];
        for (var y = 0; y < h / 2; y++)
        {
            var a = pixels.AsSpan(y * stride, stride);
            var b = pixels.AsSpan((h - 1 - y) * stride, stride);
            a.CopyTo(tmp);
            b.CopyTo(a);
            tmp.CopyTo(b);
        }
    }

    private static bool DecodeRle(ReadOnlySpan<byte> bits, int w, int h, bool rle4, byte[] palette, byte[] output)
    {
        // Rows are decoded bottom-up into "row y"; the caller flips the result.
        int x = 0, y = 0, i = 0;
        void Put(int index)
        {
            if (x < w && y < h)
            {
                var dst = (y * w + x) * 4;
                output[dst] = palette[index * 4];
                output[dst + 1] = palette[index * 4 + 1];
                output[dst + 2] = palette[index * 4 + 2];
                output[dst + 3] = 255;
            }

            x++;
        }

        while (i + 1 < bits.Length)
        {
            int count = bits[i++];
            int value = bits[i++];
            if (count > 0)
            {
                for (var n = 0; n < count; n++)
                    Put(rle4 ? (n % 2 == 0 ? value >> 4 : value & 0xF) : value);
                continue;
            }

            switch (value)
            {
                case 0: x = 0; y++; break;
                case 1: return true;
                case 2:
                    if (i + 1 >= bits.Length)
                        return true;
                    x += bits[i++];
                    y += bits[i++];
                    break;
                default:
                {
                    var bytes = rle4 ? (value + 1) / 2 : value;
                    if (i + bytes > bits.Length)
                        return true;
                    for (var n = 0; n < value; n++)
                    {
                        var b = bits[i + (rle4 ? n / 2 : n)];
                        Put(rle4 ? (n % 2 == 0 ? b >> 4 : b & 0xF) : b);
                    }

                    i += (bytes + 1) & ~1;
                    break;
                }
            }
        }

        return true;
    }
}
