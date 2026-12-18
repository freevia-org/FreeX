using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Free.Shared.Pdf;
using FreeX.App.Presentation.Drawing;
using FreeX.App.Presentation.Drawing.Metafile;
using FreeX.App.Presentation.PageLayout;

namespace FreeX.App.Services;

/// <summary>Replays the cached OLE presentation in the PDF coordinate system.</summary>
internal static class OlePreviewPdfRenderer
{
    public static void Add(List<PdfDrawOp> output, PagePictureBlock picture, double pageHeight, double sx, double sy)
    {
        var plan = picture.OlePreview!;
        var box = picture.Bounds;
        var x = box.Left * sx;
        var y = pageHeight - box.Bottom * sy;
        var w = box.Width * sx;
        var h = box.Height * sy;
        var ops = new List<PdfDrawOp>();
        if (plan is { Kind: OleObjectPreviewKind.Raster, RasterBytes: { } raster } &&
            ResolvePdfRaster(raster) is { } resolved)
        {
            ops.Add(new PdfImage(x, y, w, h, resolved.Bytes, resolved.Mime));
        }
        else if (plan is { Kind: OleObjectPreviewKind.Metafile, Metafile: { } meta } &&
                 meta.Bounds.Width > 0 && meta.Bounds.Height > 0)
        {
            var dx = w / meta.Bounds.Width;
            var dy = h / meta.Bounds.Height;
            double X(double value) => x + (value - meta.Bounds.X) * dx;
            double Y(double value) => y + h - (value - meta.Bounds.Y) * dy;
            static PdfColor Color(MetafileColor c) => new(c.R, c.G, c.B);
            foreach (var command in meta.Commands)
            {
                switch (command)
                {
                    case MetafilePathCommand path:
                        var contours = path.Figures.Where(f => f.Points.Count >= 2).Select(f =>
                            new PdfPathContour(new PdfPathPoint(X(f.Points[0].X), Y(f.Points[0].Y)),
                                f.Points.Skip(1).Select(p => PdfPathSegment.LineTo(new PdfPathPoint(X(p.X), Y(p.Y)))).ToArray(),
                                f.IsClosed)).ToArray();
                        if (contours.Length > 0)
                            ops.Add(new PdfPath(contours, path.Fill is { } fill ? Color(fill) : null,
                                path.Stroke is { } stroke ? Color(stroke) : null, path.StrokeWidth * (dx + dy) / 2));
                        break;
                    case MetafileTextCommand text when text.EmHeight > 0 && text.Text.Length > 0:
                        var size = text.EmHeight * dy;
                        var face = (text.FontWeight >= 600, text.Italic) switch
                        {
                            (true, true) => PdfFontFace.BoldItalic, (true, false) => PdfFontFace.Bold,
                            (false, true) => PdfFontFace.Italic, _ => PdfFontFace.Regular
                        };
                        var tx = X(text.X);
                        var ty = Y(text.Y);
                        var width = text.AdvanceWidth * dx;
                        var left = tx - (text.Anchor == MetafileTextAnchor.Center ? width / 2 :
                            text.Anchor == MetafileTextAnchor.Right ? width : 0);
                        var baseline = ty + (text.Baseline == MetafileTextBaseline.Top ? -size * 0.8 :
                            text.Baseline == MetafileTextBaseline.Bottom ? size * 0.2 : 0);
                        PdfDrawOp textOp = new PdfText(left, baseline, size, face, Color(text.Color), text.Text, text.FontFamily);
                        if (text.AngleDegrees != 0)
                            textOp = new PdfRotationGroup(tx, ty, text.AngleDegrees, [textOp]);
                        ops.Add(textOp);
                        if (text.Underline && width > 0)
                            ops.Add(new PdfPath([new PdfPathContour(new PdfPathPoint(left, baseline - size * 0.1),
                                [PdfPathSegment.LineTo(new PdfPathPoint(left + width, baseline - size * 0.1))], false)],
                                null, Color(text.Color), Math.Max(0.1, size / 16)));
                        break;
                    case MetafileImageCommand image when image.Destination.Width > 0 && image.Destination.Height > 0:
                        var bytes = image.EncodedImage ?? EncodePng(image);
                        if (bytes is null) break;
                        var dest = image.Destination;
                        var type = bytes.Length > 2 && bytes[0] == 0xff && bytes[1] == 0xd8 ? "image/jpeg" : "image/png";
                        ops.Add(new PdfImage(X(dest.X), Y(dest.Bottom), dest.Width * dx, dest.Height * dy, bytes, type));
                        break;
                }
            }
        }
        else
        {
            ops.Add(new PdfFillRect(x, y, w, h, new PdfColor(255, 255, 255)));
            ops.Add(new PdfStrokeRect(x, y, w, h, new PdfColor(128, 128, 128), 0.75));
            ops.Add(new PdfText(x + 3, y + h / 2, Math.Min(8, h / 2), PdfFontFace.Regular,
                new PdfColor(64, 64, 64), plan.Label));
        }
        output.Add(new PdfClipGroup(x, y, w, h, ops));
    }

    private static string? RasterMimeType(byte[] bytes) =>
        bytes.AsSpan().StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }) ? "image/png" :
        bytes.AsSpan().StartsWith(new byte[] { 0xff, 0xd8, 0xff }) ? "image/jpeg" : null;

    private static (byte[] Bytes, string Mime)? ResolvePdfRaster(byte[] bytes)
    {
        if (RasterMimeType(bytes) is { } mime)
            return (bytes, mime);
        if (OleRasterDecoder.TryDecode(bytes) is { } pixels &&
            EncodePng(new MetafileImageCommand(default, pixels.Width, pixels.Height, pixels.Bgra, null)) is { } png)
            return (png, "image/png");
        return null;
    }

    // EMF bitmap records may contain straight-alpha BGRA pixels instead of an encoded image.
    private static byte[]? EncodePng(MetafileImageCommand image)
    {
        if (image.Pixels is not { } pixels || image.PixelWidth <= 0 || image.PixelHeight <= 0 ||
            (long)image.PixelWidth * image.PixelHeight * 4 > pixels.Length)
            return null;
        using var output = new MemoryStream();
        output.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        void Chunk(string name, byte[] data)
        {
            Span<byte> size = stackalloc byte[4];
            BinaryPrimitives.WriteInt32BigEndian(size, data.Length);
            output.Write(size);
            var tag = Encoding.ASCII.GetBytes(name);
            output.Write(tag);
            output.Write(data);
            uint crc = 0xffffffff;
            foreach (var b in tag.Concat(data))
            {
                crc ^= b;
                for (var i = 0; i < 8; i++) crc = (crc >> 1) ^ ((crc & 1) != 0 ? 0xedb88320u : 0);
            }
            BinaryPrimitives.WriteUInt32BigEndian(size, ~crc);
            output.Write(size);
        }
        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, image.PixelWidth);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), image.PixelHeight);
        header[8] = 8;
        header[9] = 6;
        Chunk("IHDR", header);
        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Fastest, true))
        {
            for (var row = 0; row < image.PixelHeight; row++)
            {
                zlib.WriteByte(0);
                for (var col = 0; col < image.PixelWidth; col++)
                {
                    var i = (row * image.PixelWidth + col) * 4;
                    zlib.WriteByte(pixels[i + 2]); zlib.WriteByte(pixels[i + 1]);
                    zlib.WriteByte(pixels[i]); zlib.WriteByte(pixels[i + 3]);
                }
            }
        }
        Chunk("IDAT", compressed.ToArray());
        Chunk("IEND", []);
        return output.ToArray();
    }
}
