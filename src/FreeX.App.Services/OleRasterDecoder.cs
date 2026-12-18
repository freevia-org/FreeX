using System.Buffers.Binary;
using System.Numerics;

namespace FreeX.App.Services;

/// <summary>Decodes the first GIF frame or an uncompressed Windows bitmap to straight-alpha BGRA.</summary>
internal static class OleRasterDecoder
{
    private const int MaxPixels = 16 * 1024 * 1024;
    internal sealed record Pixels(int Width, int Height, byte[] Bgra);

    public static Pixels? TryDecode(byte[] bytes)
    {
        try
        {
            if (bytes.AsSpan().StartsWith("BM"u8)) return Bitmap(bytes);
            if (bytes.AsSpan().StartsWith("GIF87a"u8) || bytes.AsSpan().StartsWith("GIF89a"u8)) return Gif(bytes);
        }
        catch (Exception ex) when (ex is ArgumentException or IndexOutOfRangeException or OverflowException)
        {
            // A truncated or malformed preview can still be displayed as a labeled object.
        }
        return null;
    }

    private static bool ValidSize(int width, int height) =>
        width > 0 && height > 0 && (long)width * height <= MaxPixels;

    private static Pixels? Bitmap(ReadOnlySpan<byte> b)
    {
        if (b.Length < 54) return null;
        var start = BinaryPrimitives.ReadInt32LittleEndian(b[10..]);
        var header = BinaryPrimitives.ReadInt32LittleEndian(b[14..]);
        if (header < 40 || header > b.Length - 14 || start < 14 + header || start > b.Length) return null;
        var width = BinaryPrimitives.ReadInt32LittleEndian(b[18..]);
        var signedHeight = BinaryPrimitives.ReadInt32LittleEndian(b[22..]);
        if (signedHeight == int.MinValue) return null;
        var height = Math.Abs(signedHeight);
        var planes = BinaryPrimitives.ReadUInt16LittleEndian(b[26..]);
        var bits = BinaryPrimitives.ReadUInt16LittleEndian(b[28..]);
        var compression = BinaryPrimitives.ReadUInt32LittleEndian(b[30..]);
        if (!ValidSize(width, height) || planes != 1 || bits is not (1 or 4 or 8 or 16 or 24 or 32) ||
            (compression != 0 && !(compression == 3 && bits is 16 or 32))) return null;
        uint redMask = 0x7c00, greenMask = 0x03e0, blueMask = 0x001f, alphaMask = 0;
        if (compression == 3)
        {
            if (start < 66 || (header != 40 && header < 52)) return null;
            redMask = BinaryPrimitives.ReadUInt32LittleEndian(b[54..]);
            greenMask = BinaryPrimitives.ReadUInt32LittleEndian(b[58..]);
            blueMask = BinaryPrimitives.ReadUInt32LittleEndian(b[62..]);
            if (header >= 56)
                alphaMask = BinaryPrimitives.ReadUInt32LittleEndian(b[66..]);
            if (redMask == 0 || greenMask == 0 || blueMask == 0) return null;
        }
        var stride = ((long)width * bits + 31) / 32 * 4;
        if (stride * height > b.Length - start) return null;
        var paletteCount = bits <= 8 ? BinaryPrimitives.ReadUInt32LittleEndian(b[46..]) : 0;
        if (bits <= 8 && paletteCount == 0) paletteCount = 1u << bits;
        if (paletteCount > 256 || 14L + header + paletteCount * 4 > start) return null;
        var pixels = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        {
            var row = b.Slice(start + (int)(stride * (signedHeight > 0 ? height - 1 - y : y)), (int)stride);
            for (var x = 0; x < width; x++)
            {
                var target = (y * width + x) * 4;
                if (bits <= 8)
                {
                    var index = bits == 8 ? row[x] : bits == 4 ? (row[x / 2] >> (4 - (x % 2) * 4)) & 15 :
                        (row[x / 8] >> (7 - x % 8)) & 1;
                    if (index >= paletteCount) return null;
                    var p = 14 + header + index * 4;
                    b.Slice(p, 3).CopyTo(pixels.AsSpan(target, 3));
                }
                else if (bits == 16 || compression == 3)
                {
                    var value = bits == 16 ? BinaryPrimitives.ReadUInt16LittleEndian(row[(x * 2)..]) :
                        BinaryPrimitives.ReadUInt32LittleEndian(row[(x * 4)..]);
                    pixels[target] = Channel(value, blueMask);
                    pixels[target + 1] = Channel(value, greenMask);
                    pixels[target + 2] = Channel(value, redMask);
                }
                else row.Slice(x * (bits / 8), 3).CopyTo(pixels.AsSpan(target, 3));
                // BI_RGB's fourth byte is reserved. V4/V5 bitmaps may declare an alpha mask.
                pixels[target + 3] = alphaMask != 0 ? Channel(bits == 16
                    ? BinaryPrimitives.ReadUInt16LittleEndian(row[(x * 2)..])
                    : BinaryPrimitives.ReadUInt32LittleEndian(row[(x * 4)..]), alphaMask) : (byte)255;
            }
        }
        return new Pixels(width, height, pixels);
    }

    private static byte Channel(uint value, uint mask)
    {
        var shift = BitOperations.TrailingZeroCount(mask);
        var maximum = mask >> shift;
        return (byte)(((ulong)((value & mask) >> shift) * 255 + maximum / 2) / maximum);
    }

    private static Pixels? Gif(byte[] bytes)
    {
        var pos = 6;
        int Read16()
        {
            var value = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(pos, 2));
            pos += 2;
            return value;
        }
        int ReadByte() => bytes[pos++];
        byte[] ReadBytes(int count)
        {
            var result = bytes.AsSpan(pos, count).ToArray();
            pos += count;
            return result;
        }
        byte[] ReadBlocks()
        {
            using var stream = new MemoryStream();
            for (var count = ReadByte(); count != 0; count = ReadByte()) stream.Write(ReadBytes(count));
            return stream.ToArray();
        }
        var width = Read16();
        var height = Read16();
        if (!ValidSize(width, height)) return null;
        var flags = ReadByte();
        var background = ReadByte();
        ReadByte();
        var global = (flags & 128) != 0 ? ReadBytes(3 * (2 << (flags & 7))) : null;
        var transparent = -1;
        while (pos < bytes.Length)
        {
            var marker = ReadByte();
            if (marker == 0x3b) return null;
            if (marker == 0x21)
            {
                var label = ReadByte();
                var extension = ReadBlocks();
                if (label == 0xf9 && extension.Length >= 4)
                    transparent = (extension[0] & 1) != 0 ? extension[3] : -1;
                continue;
            }
            if (marker != 0x2c) return null;
            var left = Read16();
            var top = Read16();
            var frameWidth = Read16();
            var frameHeight = Read16();
            var frameFlags = ReadByte();
            if (!ValidSize(frameWidth, frameHeight) || left + frameWidth > width || top + frameHeight > height) return null;
            var palette = (frameFlags & 128) != 0 ? ReadBytes(3 * (2 << (frameFlags & 7))) : global;
            if (palette is null) return null;
            var minimumCodeSize = ReadByte();
            var compressed = ReadBlocks();
            var indices = DecodeLzw(compressed, minimumCodeSize, frameWidth * frameHeight);
            if (indices is null) return null;
            var pixels = new byte[width * height * 4];
            void SetPixel(int x, int y, int index, byte[] colors)
            {
                if (index * 3 + 2 >= colors.Length) throw new ArgumentException("Invalid GIF palette index.");
                var target = (y * width + x) * 4;
                pixels[target] = colors[index * 3 + 2];
                pixels[target + 1] = colors[index * 3 + 1];
                pixels[target + 2] = colors[index * 3];
                pixels[target + 3] = 255;
            }
            if (transparent < 0 && global is not null && background * 3 + 2 < global.Length)
                for (var y = 0; y < height; y++)
                for (var x = 0; x < width; x++) SetPixel(x, y, background, global);
            var source = 0;
            void Row(int row)
            {
                for (var x = 0; x < frameWidth; x++)
                {
                    var index = indices[source++];
                    if (index != transparent) SetPixel(left + x, top + row, index, palette);
                }
            }
            if ((frameFlags & 64) == 0)
                for (var row = 0; row < frameHeight; row++) Row(row);
            else
                foreach (var (first, step) in new[] { (0, 8), (4, 8), (2, 4), (1, 2) })
                    for (var row = first; row < frameHeight; row += step) Row(row);
            return new Pixels(width, height, pixels);
        }
        return null;
    }

    private static byte[]? DecodeLzw(byte[] input, int minimum, int length)
    {
        if (minimum is < 2 or > 8) return null;
        var clear = 1 << minimum;
        var end = clear + 1;
        var next = end + 1;
        var size = minimum + 1;
        var prefix = new int[4096];
        var suffix = new byte[4096];
        var stack = new byte[4096];
        var result = new byte[length];
        var bit = 0;
        var written = 0;
        var previous = -1;
        byte first = 0;
        while ((long)bit + size <= (long)input.Length * 8)
        {
            var code = 0;
            for (var i = 0; i < size; i++, bit++) code |= ((input[bit / 8] >> (bit % 8)) & 1) << i;
            if (code == clear) { next = end + 1; size = minimum + 1; previous = -1; continue; }
            if (code == end) return written == length ? result : null;
            if (code > next || (code == next && previous < 0)) return null;
            var current = code;
            var count = 0;
            if (current == next) { stack[count++] = first; current = previous; }
            while (current >= clear)
            {
                if (current >= next || count >= stack.Length - 1) return null;
                stack[count++] = suffix[current];
                current = prefix[current];
            }
            first = (byte)current;
            stack[count++] = first;
            if (count > length - written) return null;
            while (count > 0) result[written++] = stack[--count];
            if (previous >= 0 && next < 4096)
            {
                prefix[next] = previous;
                suffix[next++] = first;
                if (next == (1 << size) && size < 12) size++;
            }
            previous = code;
        }
        return null;
    }
}
