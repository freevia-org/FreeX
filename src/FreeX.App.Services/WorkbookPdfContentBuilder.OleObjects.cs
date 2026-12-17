using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Free.Shared.Pdf;
using FreeX.App.Presentation.Drawing;
using FreeX.App.Presentation.Drawing.Metafile;
using FreeX.App.Presentation.PageLayout;

namespace FreeX.App.Services;

public static partial class WorkbookPdfContentBuilder
{
    private static void AddOleObjectOps(
        List<PdfDrawOp> ops, PageOleObjectBlock block, double pageHeight, double scaleX, double scaleY)
    {
        var bounds = block.Bounds;
        var clip = block.BodyClip;
        var x = bounds.Left * scaleX;
        var y = pageHeight - bounds.Bottom * scaleY;
        var width = bounds.Width * scaleX;
        var height = bounds.Height * scaleY;
        if (width <= 0 || height <= 0)
            return;

        var children = new List<PdfDrawOp>();
        var preview = OleObjectPreviewPlanner.GetPlan(block.Model);
        if (preview.Kind == OleObjectPreviewKind.Metafile && preview.Metafile is { } drawing &&
            drawing.Bounds.Width > 0 && drawing.Bounds.Height > 0)
        {
            AddOleMetafileOps(children, drawing, x, y, width, height);
        }
        else if (preview.Kind == OleObjectPreviewKind.Raster && preview.RasterBytes is { } bytes &&
                 TryOlePdfImage(bytes, out var image, out var contentType))
        {
            children.Add(new PdfImage(x, y, width, height, image, contentType));
        }
        else
        {
            AddOlePlaceholder(children, preview.Label, x, y, width, height);
        }

        ops.Add(new PdfClipGroup(clip.Left * scaleX, pageHeight - clip.Bottom * scaleY,
            clip.Width * scaleX, clip.Height * scaleY,
            [new PdfClipGroup(x, y, width, height, children)]));
    }

    private static void AddOlePlaceholder(List<PdfDrawOp> ops, string label,
        double x, double y, double width, double height)
    {
        ops.Add(new PdfFillRect(x, y, width, height, new PdfColor(255, 255, 255)));
        ops.Add(new PdfStrokeRect(x, y, width, height, new PdfColor(128, 128, 128), 0.75));
        if (!string.IsNullOrWhiteSpace(label) && width > 6 && height > 6)
            ops.Add(new PdfText(x + 3, y + height / 2 - 3, Math.Min(8, height - 4),
                PdfFontFace.Regular, new PdfColor(64, 64, 64), label));
    }

    private static void AddOleMetafileOps(List<PdfDrawOp> ops, MetafileDrawing drawing,
        double x, double y, double width, double height)
    {
        var sx = width / drawing.Bounds.Width;
        var sy = height / drawing.Bounds.Height;
        PdfPathPoint Point(MetafilePoint p) => new(x + (p.X - drawing.Bounds.X) * sx,
            y + height - (p.Y - drawing.Bounds.Y) * sy);
        static PdfColor Color(MetafileColor c) => new(c.R, c.G, c.B);
        foreach (var command in drawing.Commands)
        {
            switch (command)
            {
                case MetafilePathCommand path:
                    var contours = path.Figures.Where(f => f.Points.Count >= 2).Select(f =>
                        new PdfPathContour(Point(f.Points[0]),
                            f.Points.Skip(1).Select(p => PdfPathSegment.LineTo(Point(p))).ToArray(),
                            f.IsClosed)).ToArray();
                    if (contours.Length == 0) break;
                    var fill = path.Fill is { } f && f.A > 0 ? Color(f) : (PdfColor?)null;
                    var stroke = path.Stroke is { } s && s.A > 0 ? Color(s) : (PdfColor?)null;
                    if (fill is null && stroke is null) break;
                    PdfDrawOp op = new PdfPath(contours, fill, stroke, path.StrokeWidth * (sx + sy) / 2, EvenOddFill: path.EvenOddFill);
                    var alpha = Math.Max(path.Fill?.A ?? 0, path.Stroke?.A ?? 0);
                    if (alpha < 255) op = new PdfOpacityGroup(alpha / 255d, [op]);
                    ops.Add(op);
                    break;
                case MetafileTextCommand text when text.EmHeight > 0 && text.Color.A > 0:
                    var origin = Point(new MetafilePoint(text.X, text.Y));
                    var size = text.EmHeight * sy;
                    var advance = text.AdvanceWidth * sx;
                    var dx = text.Anchor == MetafileTextAnchor.Center ? -advance / 2 :
                        text.Anchor == MetafileTextAnchor.Right ? -advance : 0;
                    var dy = text.Baseline == MetafileTextBaseline.Top ? -size * 0.8 :
                        text.Baseline == MetafileTextBaseline.Bottom ? size * 0.2 : 0;
                    var face = ToPdfFontFace(text.FontWeight >= 600, text.Italic);
                    PdfDrawOp textOp = new PdfText(origin.X + dx, origin.Y + dy, size, face,
                        Color(text.Color), text.Text, text.FontFamily);
                    if (text.Color.A < 255) textOp = new PdfOpacityGroup(text.Color.A / 255d, [textOp]);
                    if (text.AngleDegrees != 0)
                        textOp = new PdfRotationGroup(origin.X, origin.Y, text.AngleDegrees, [textOp]);
                    ops.Add(textOp);
                    break;
                case MetafileImageCommand image when image.Destination.Width > 0 && image.Destination.Height > 0:
                    var dest = image.Destination;
                    var imageBytes = image.EncodedImage ?? EncodeOleBgraPng(image.PixelWidth, image.PixelHeight, image.Pixels);
                    if (imageBytes is not null && TryOlePdfImage(imageBytes, out var encoded, out var type))
                    {
                        var corner = Point(new MetafilePoint(dest.X, dest.Y + dest.Height));
                        ops.Add(new PdfImage(corner.X, corner.Y, dest.Width * sx, dest.Height * sy, encoded, type));
                    }
                    break;
            }
        }
    }

    private static bool TryOlePdfImage(byte[] bytes, out byte[] image, out string contentType)
    {
        image = bytes;
        var format = ImageHeader.Detect(bytes);
        contentType = format switch
        {
            ImageHeaderFormat.Png => "image/png",
            ImageHeaderFormat.Jpeg => "image/jpeg",
            _ => ""
        };
        if (contentType.Length != 0)
            return true;

        // The portable PDF backends accept PNG/JPEG. Decode a BMP's DIB with the same
        // bounded decoder used for EMF bitmap records and encode the result as PNG.
        if (format != ImageHeaderFormat.Bmp || bytes.Length < 26)
            return false;
        var offset = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(10));
        if (offset < 26 || offset > bytes.Length)
            return false;
        var header = bytes.AsSpan(14, (int)offset - 14);
        if (header.Length >= 12 && BinaryPrimitives.ReadInt32LittleEndian(header[8..]) == int.MinValue)
            return false;
        if (!DibDecoder.TryDecode(header, bytes.AsSpan((int)offset), 16_777_216,
                out var width, out var height, out var pixels, out var encoded))
            return false;
        var png = encoded is not null && ImageHeader.Detect(encoded) == ImageHeaderFormat.Png
            ? encoded : EncodeOleBgraPng(width, height, pixels);
        if (png is null)
            return false;
        image = png;
        contentType = "image/png";
        return true;
    }

    // EMF bitmaps are decoded as straight-alpha BGRA. Encode them losslessly for both PDF backends.
    private static byte[]? EncodeOleBgraPng(int width, int height, byte[]? pixels)
    {
        if (pixels is null || width <= 0 || height <= 0 ||
            (long)width * height > 16_777_216 || (long)width * height * 4 > pixels.Length)
            return null;
        using var output = new MemoryStream();
        output.Write(ImageHeader.PngSignature);
        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        header[8] = 8;
        header[9] = 6;
        WriteOlePngChunk(output, "IHDR", header);
        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Fastest, true))
        {
            var row = new byte[1 + width * 4];
            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    var src = (y * width + x) * 4;
                    var dst = 1 + x * 4;
                    row[dst] = pixels[src + 2];
                    row[dst + 1] = pixels[src + 1];
                    row[dst + 2] = pixels[src];
                    row[dst + 3] = pixels[src + 3];
                }
                zlib.Write(row);
            }
        }
        WriteOlePngChunk(output, "IDAT", compressed.ToArray());
        WriteOlePngChunk(output, "IEND", []);
        return output.ToArray();
    }

    private static void WriteOlePngChunk(Stream output, string name, byte[] data)
    {
        Span<byte> number = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(number, data.Length);
        output.Write(number);
        var type = Encoding.ASCII.GetBytes(name);
        output.Write(type);
        output.Write(data);
        uint crc = 0xffffffff;
        foreach (var b in type.Concat(data))
        {
            crc ^= b;
            for (var bit = 0; bit < 8; bit++)
                crc = (crc >> 1) ^ ((crc & 1) != 0 ? 0xedb88320u : 0);
        }
        BinaryPrimitives.WriteUInt32BigEndian(number, ~crc);
        output.Write(number);
    }
}
