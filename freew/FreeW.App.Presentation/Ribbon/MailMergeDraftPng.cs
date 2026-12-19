using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Free.Shared.Drawing;

namespace FreeW.App.Presentation.Ribbon;

/// <summary>Rebuilds a restricted PNG from pixel scanlines, never copying ancillary metadata.</summary>
internal static class MailMergeDraftPng
{
    private static readonly byte[] Signature = ImageHeader.PngSignature.ToArray();
    private static readonly uint[] CrcTable = CreateCrcTable();

    private static uint[] CreateCrcTable()
    {
        var table = new uint[256];
        for (var n = 0; n < table.Length; n++)
        {
            var value = (uint)n;
            for (var i = 0; i < 8; i++)
                value = (value >> 1) ^ ((value & 1) == 0 ? 0u : 0xedb88320u);
            table[n] = value;
        }
        return table;
    }

    public static byte[] Sanitize(byte[] data)
    {
        static InvalidDataException Unsupported() => new("This image is not a supported, safely sanitizable PNG.");
        if (data.Length > 32 * 1024 * 1024 || !data.AsSpan().StartsWith(Signature))
            throw Unsupported();

        byte[]? header = null;
        var width = 0;
        var height = 0;
        var channels = 0;
        var seenData = false;
        var dataEnded = false;
        var ended = false;
        using var compressed = new MemoryStream();
        var offset = Signature.Length;
        while (offset <= data.Length - 12)
        {
            var size = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(offset, 4));
            if (size > (uint)(data.Length - offset - 12))
                throw Unsupported();
            var length = (int)size;
            var typeBytes = data.AsSpan(offset + 4, 4);
            var type = Encoding.ASCII.GetString(typeBytes);
            var payload = data.AsSpan(offset + 8, length);
            var crc = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(offset + 8 + length, 4));
            if (Crc(typeBytes, payload) != crc || header is null && type != "IHDR")
                throw Unsupported();

            switch (type)
            {
                case "IHDR":
                    if (header is not null || length != 13 || payload[8] != 8 || payload[10] != 0 || payload[11] != 0 || payload[12] != 0)
                        throw Unsupported();
                    var w = BinaryPrimitives.ReadUInt32BigEndian(payload);
                    var h = BinaryPrimitives.ReadUInt32BigEndian(payload[4..]);
                    if (w == 0 || h == 0 || (ulong)w * h > 8_000_000)
                        throw Unsupported();
                    width = (int)w;
                    height = (int)h;
                    channels = payload[9] switch { 0 => 1, 2 => 3, 4 => 2, 6 => 4, _ => 0 };
                    if (channels == 0)
                        throw Unsupported();
                    header = payload.ToArray();
                    break;
                case "IDAT":
                    if (dataEnded)
                        throw Unsupported();
                    seenData = true;
                    compressed.Write(payload);
                    break;
                case "tEXt":
                case "zTXt":
                case "iTXt":
                case "tIME":
                    // Discard textual metadata, including compressed text, without inflating it.
                    if (seenData) dataEnded = true;
                    break;
                case "IEND":
                    if (length != 0 || !seenData || offset + 12 != data.Length)
                        throw Unsupported();
                    ended = true;
                    break;
                default:
                    // EXIF can affect orientation; profiles, animation, palettes and unknown chunks
                    // cannot be dropped without potentially changing the displayed image.
                    throw Unsupported();
            }
            offset += length + 12;
            if (ended) break;
        }
        if (!ended || header is null)
            throw Unsupported();

        var stride = checked(width * channels + 1);
        var pixels = new byte[checked(stride * height)];
        compressed.Position = 0;
        using (var inflater = new ZLibStream(compressed, CompressionMode.Decompress, leaveOpen: true))
        {
            inflater.ReadExactly(pixels);
            if (inflater.ReadByte() != -1)
                throw Unsupported();
        }
        // Reverse PNG filters before clearing transparent color channels. Re-encode with filter 0
        // so neither the original filtered bytes nor RGB under zero alpha survive in the draft.
        for (var row = 0; row < height; row++)
        {
            var start = row * stride;
            var filter = pixels[start];
            if (filter > 4)
                throw Unsupported();
            for (var column = 0; column < stride - 1; column++)
            {
                var index = start + 1 + column;
                var left = column >= channels ? pixels[index - channels] : 0;
                var up = row > 0 ? pixels[index - stride] : 0;
                var upperLeft = row > 0 && column >= channels ? pixels[index - stride - channels] : 0;
                var predictor = filter switch
                {
                    0 => 0,
                    1 => left,
                    2 => up,
                    3 => (left + up) / 2,
                    _ => Paeth(left, up, upperLeft)
                };
                pixels[index] = unchecked((byte)(pixels[index] + predictor));
            }
            pixels[start] = 0;
        }
        // Filtering can reference the preceding row, so clear colors only after all rows are decoded.
        if (channels is 2 or 4)
        {
            for (var row = 0; row < height; row++)
            {
                var start = row * stride;
                for (var column = 0; column < stride - 1; column += channels)
                {
                    var index = start + 1 + column;
                    if (pixels[index + channels - 1] == 0)
                        pixels.AsSpan(index, channels - 1).Clear();
                }
            }
        }

        // Recompression discards any trailing compressed bytes, not just PNG-level metadata.
        using var encoded = new MemoryStream();
        using (var deflater = new ZLibStream(encoded, CompressionLevel.Optimal, leaveOpen: true))
            deflater.Write(pixels);
        using var output = new MemoryStream();
        output.Write(Signature);
        WriteChunk(output, "IHDR", header);
        WriteChunk(output, "IDAT", encoded.ToArray());
        WriteChunk(output, "IEND", []);
        return output.ToArray();
    }

    private static int Paeth(int left, int up, int upperLeft)
    {
        var estimate = left + up - upperLeft;
        var a = Math.Abs(estimate - left);
        var b = Math.Abs(estimate - up);
        var c = Math.Abs(estimate - upperLeft);
        return a <= b && a <= c ? left : b <= c ? up : upperLeft;
    }

    private static void WriteChunk(Stream output, string type, byte[] payload)
    {
        var name = Encoding.ASCII.GetBytes(type);
        Span<byte> number = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(number, (uint)payload.Length);
        output.Write(number);
        output.Write(name);
        output.Write(payload);
        BinaryPrimitives.WriteUInt32BigEndian(number, Crc(name, payload));
        output.Write(number);
    }

    private static uint Crc(ReadOnlySpan<byte> type, ReadOnlySpan<byte> payload)
    {
        static uint Update(uint crc, ReadOnlySpan<byte> bytes)
        {
            foreach (var b in bytes)
            {
                crc = (crc >> 8) ^ CrcTable[(crc ^ b) & 255];
            }
            return crc;
        }
        return ~Update(Update(uint.MaxValue, type), payload);
    }
}
