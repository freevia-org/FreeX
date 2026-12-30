using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Free.Shared.Metafiles;
using Free.Shared.Pdf;

namespace FreeW.App.Avalonia;

/// <summary>Maps a decoded metafile into a clipped PDF rectangle in bottom-left, y-up points.</summary>
internal static class MetafilePdfReplay
{
    internal static PdfClipGroup? TryCreate(MetafileDrawing drawing, double x, double y, double width, double height)
    {
        ArgumentNullException.ThrowIfNull(drawing);
        var bounds = drawing.Bounds;
        if (!Finite(x, y, width, height, bounds.X, bounds.Y, bounds.Width, bounds.Height) ||
            width <= 0 || height <= 0 || bounds.Width <= 0 || bounds.Height <= 0)
            return null;

        var sx = width / bounds.Width;
        var sy = height / bounds.Height;
        if (!Finite(sx, sy) || sx <= 0 || sy <= 0)
            return null;

        double X(double value) => x + (value - bounds.X) * sx;
        double Y(double value) => y + height - (value - bounds.Y) * sy;
        var ops = new List<PdfDrawOp>();

        foreach (var command in drawing.Commands)
        {
            switch (command)
            {
                case MetafilePathCommand path:
                {
                    if (!double.IsFinite(path.StrokeWidth) || path.StrokeWidth < 0 ||
                        path.Figures.Any(f => f.Points.Any(p => !Finite(p.X, p.Y, X(p.X), Y(p.Y)))))
                        return null;
                    var contours = path.Figures.Where(f => f.Points.Count >= 2).Select(f =>
                        new PdfPathContour(new PdfPathPoint(X(f.Points[0].X), Y(f.Points[0].Y)),
                            f.Points.Skip(1).Select(p => PdfPathSegment.LineTo(new PdfPathPoint(X(p.X), Y(p.Y)))).ToArray(),
                            f.IsClosed)).ToArray();
                    if (contours.Length == 0) break;

                    // PDF RGB colors have no alpha. Apply opacity to each paint operation so
                    // independently translucent fill and stroke retain their own alpha.
                    var strokeWidth = path.StrokeWidth * (sx + sy) / 2;
                    if (!double.IsFinite(strokeWidth)) return null;
                    if (path.Fill is { A: > 0 } fill && path.Stroke is { A: > 0 } stroke && fill.A == stroke.A)
                    {
                        AddWithAlpha(ops, new PdfPath(contours, Color(fill), Color(stroke), strokeWidth,
                            EvenOddFill: path.EvenOddFill), fill.A);
                    }
                    else
                    {
                        if (path.Fill is { A: > 0 } f)
                            AddWithAlpha(ops, new PdfPath(contours, Color(f), null, 0,
                                EvenOddFill: path.EvenOddFill), f.A);
                        if (path.Stroke is { A: > 0 } s)
                            AddWithAlpha(ops, new PdfPath(contours, null, Color(s), strokeWidth,
                                EvenOddFill: path.EvenOddFill), s.A);
                    }
                    break;
                }
                case MetafileTextCommand text:
                {
                    if (!Finite(text.X, text.Y, text.EmHeight, text.AngleDegrees, text.AdvanceWidth) ||
                        text.EmHeight <= 0 || text.AdvanceWidth < 0 ||
                        !Enum.IsDefined(text.Anchor) || !Enum.IsDefined(text.Baseline))
                        return null;
                    if (text.Text.Length == 0 || text.Color.A == 0) break;
                    var size = text.EmHeight * sy;
                    var tx = X(text.X);
                    var ty = Y(text.Y);
                    var advance = text.AdvanceWidth * sx;
                    var left = tx - (text.Anchor == MetafileTextAnchor.Center ? advance / 2 :
                        text.Anchor == MetafileTextAnchor.Right ? advance : 0);
                    var baseline = ty + (text.Baseline == MetafileTextBaseline.Top ? -size * 0.8 :
                        text.Baseline == MetafileTextBaseline.Bottom ? size * 0.2 : 0);
                    if (!Finite(size, tx, ty, advance, left, baseline)) return null;
                    var face = (text.FontWeight >= 600, text.Italic) switch
                    {
                        (true, true) => PdfFontFace.BoldItalic,
                        (true, false) => PdfFontFace.Bold,
                        (false, true) => PdfFontFace.Italic,
                        _ => PdfFontFace.Regular
                    };
                    var children = new List<PdfDrawOp>
                    {
                        new PdfText(left, baseline, size, face, Color(text.Color), text.Text, text.FontFamily)
                            { HorizontalScale = sx / sy }
                    };
                    if (text.Underline && advance > 0)
                        children.Add(new PdfPath([new PdfPathContour(
                            new PdfPathPoint(left, baseline - size * 0.1),
                            [PdfPathSegment.LineTo(new PdfPathPoint(left + advance, baseline - size * 0.1))],
                            false)], null, Color(text.Color), Math.Max(0.1, size / 16)));
                    // The metafile angle is clockwise in device space. Account for unequal
                    // destination scales when computing its visual angle.
                    var angle = text.AngleDegrees * Math.PI / 180;
                    var mappedAngle = Math.Atan2(Math.Sin(angle) * sy, Math.Cos(angle) * sx) * 180 / Math.PI;
                    PdfDrawOp op = text.AngleDegrees == 0
                        ? children.Count == 1 ? children[0] : new PdfOpacityGroup(1, children)
                        : new PdfRotationGroup(tx, ty, mappedAngle, children);
                    AddWithAlpha(ops, op, text.Color.A);
                    break;
                }
                case MetafileImageCommand image:
                {
                    var dest = image.Destination;
                    if (!Finite(dest.X, dest.Y, dest.Width, dest.Height) || dest.Width <= 0 || dest.Height <= 0)
                        return null;
                    var ix = X(dest.X);
                    var iy = Y(dest.Bottom);
                    var iw = dest.Width * sx;
                    var ih = dest.Height * sy;
                    if (!Finite(ix, iy, iw, ih)) return null;
                    var encoded = GetImage(image);
                    if (encoded is null) return null;
                    ops.Add(new PdfImage(ix, iy, iw, ih, encoded.Value.Bytes, encoded.Value.Mime));
                    break;
                }
                default:
                    // An unrecognized command must not silently produce a partial preview.
                    return null;
            }
        }

        return ops.Count == 0 ? null : new PdfClipGroup(x, y, width, height, ops);
    }

    private static bool Finite(params double[] values) => values.All(double.IsFinite);

    private static PdfColor Color(MetafileColor color) => new(color.R, color.G, color.B);

    private static void AddWithAlpha(List<PdfDrawOp> ops, PdfDrawOp op, byte alpha)
    {
        if (alpha == 0) return;
        ops.Add(alpha == 255 ? op : new PdfOpacityGroup(alpha / 255.0, [op]));
    }

    private static (byte[] Bytes, string Mime)? GetImage(MetafileImageCommand image)
    {
        if (image.EncodedImage is { } encoded)
        {
            if (encoded.AsSpan().StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }))
                return (encoded, "image/png");
            if (encoded.Length >= 4 && encoded[0] == 0xff && encoded[1] == 0xd8 &&
                encoded[^2] == 0xff && encoded[^1] == 0xd9)
                return (encoded, "image/jpeg");
            return null;
        }

        var width = image.PixelWidth;
        var height = image.PixelHeight;
        if (image.Pixels is not { } pixels || width <= 0 || height <= 0 ||
            (long)width * height > 16_777_216 || (long)width * height * 4 > pixels.Length)
            return null;

        // PNG stores straight RGBA; the metafile decoder supplies top-down straight BGRA.
        using var output = new MemoryStream();
        output.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        header[8] = 8;
        header[9] = 6;
        WriteChunk(output, "IHDR", header);
        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Fastest, leaveOpen: true))
        {
            var row = new byte[1 + width * 4];
            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    var source = (y * width + x) * 4;
                    var target = 1 + x * 4;
                    row[target] = pixels[source + 2];
                    row[target + 1] = pixels[source + 1];
                    row[target + 2] = pixels[source];
                    row[target + 3] = pixels[source + 3];
                }
                zlib.Write(row);
            }
        }
        WriteChunk(output, "IDAT", compressed.ToArray());
        WriteChunk(output, "IEND", []);
        return (output.ToArray(), "image/png");
    }

    private static void WriteChunk(Stream output, string name, byte[] data)
    {
        Span<byte> number = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(number, data.Length);
        output.Write(number);
        var tag = Encoding.ASCII.GetBytes(name);
        output.Write(tag);
        output.Write(data);
        uint crc = 0xffffffff;
        foreach (var b in tag.Concat(data))
        {
            crc ^= b;
            for (var i = 0; i < 8; i++) crc = (crc >> 1) ^ ((crc & 1) != 0 ? 0xedb88320u : 0);
        }
        BinaryPrimitives.WriteUInt32BigEndian(number, ~crc);
        output.Write(number);
    }
}
