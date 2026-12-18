using System.Buffers.Binary;
using System.IO.Compression;
using FreeX.Core.Commands;
using FreeX.Core.IO;
using FreeX.Core.Model;

namespace FreeX.App.Services;

public static class EmbeddedObjectInsertion
{
    public static InsertOleObjectCommand Create(Sheet sheet, CellAddress cell, string name, string path, byte[] bytes,
        byte[]? previewPng = null, PictureInsertionSize? previewSize = null, bool displayAsIcon = false)
    {
        var from = new DrawingAnchorPoint(cell.Col - 1, 0, cell.Row - 1, 0);
        // Place the preview within the sheet grid using the current column and row dimensions.
        var col = from.Column;
        var row = from.Row;
        var validSize = previewPng is { Length: > 0 } && previewSize is { } previewDimensions &&
            double.IsFinite(previewDimensions.Width) && previewDimensions.Width > 0 && double.IsFinite(previewDimensions.Height) && previewDimensions.Height > 0;
        double width = validSize ? previewSize!.Value.Width : 48;
        double height = validSize ? previewSize!.Value.Height : 48;
        while (col < 16383)
        {
            var size = Math.Max(1, ExcelColumnWidthConverter.ColumnWidthToPixels(sheet.ColumnWidths.GetValueOrDefault(col + 1, sheet.DefaultColumnWidth)));
            if (width < size) break;
            width -= size;
            col++;
        }
        while (row < 1048575)
        {
            var size = Math.Max(1, sheet.RowHeights.GetValueOrDefault(row + 1, sheet.DefaultRowHeight));
            if (height < size) break;
            height -= size;
            row++;
        }
        var to = new DrawingAnchorPoint(col, (long)(width * 9525), row, (long)(height * 9525));
        return new InsertOleObjectCommand(sheet.Id, cell, new DrawingAnchorRange(from, to), name,
            OlePackagePayloadBuilder.Create(name, path, bytes), validSize ? previewPng! : CreateIcon(),
            displayAsIcon: !validSize || displayAsIcon);
    }

    private static byte[] CreateIcon()
    {
        const int size = 48;
        using var output = new MemoryStream();
        output.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, size);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), size);
        header[8] = 8;
        header[9] = 2;
        WriteChunk(output, "IHDR", header);
        using var pixels = new MemoryStream();
        using (var compressed = new ZLibStream(pixels, CompressionLevel.Optimal, true))
        {
            for (var y = 0; y < size; y++)
            {
                compressed.WriteByte(0);
                for (var x = 0; x < size; x++)
                {
                    bool paper = x >= 11 && x <= 36 && y >= 5 && y <= 42;
                    bool line = paper && (x == 11 || x == 36 || y == 5 || y == 42 ||
                        (x >= 16 && x <= 31 && y >= 17 && y <= 33 && (y - 17) % 5 == 0));
                    compressed.WriteByte(line ? (byte)68 : paper ? (byte)232 : (byte)255);
                    compressed.WriteByte(line ? (byte)100 : paper ? (byte)240 : (byte)255);
                    compressed.WriteByte(line ? (byte)145 : paper ? (byte)250 : (byte)255);
                }
            }
        }
        WriteChunk(output, "IDAT", pixels.ToArray());
        WriteChunk(output, "IEND", []);
        return output.ToArray();
    }

    private static void WriteChunk(Stream stream, string type, byte[] data)
    {
        Span<byte> number = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(number, data.Length);
        stream.Write(number);
        var name = System.Text.Encoding.ASCII.GetBytes(type);
        stream.Write(name);
        stream.Write(data);
        uint crc = 0xffffffff;
        foreach (var value in name.Concat(data))
        {
            crc ^= value;
            for (var i = 0; i < 8; i++)
                crc = (crc >> 1) ^ ((crc & 1) != 0 ? 0xedb88320u : 0);
        }
        BinaryPrimitives.WriteUInt32BigEndian(number, ~crc);
        stream.Write(number);
    }
}
