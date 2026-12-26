using System.Globalization;
using System.Xml.Linq;
using Free.Shared.Drawing;
using Free.Shared.Drawing.ConditionalFormatting;
using FreeX.Core.Model;

namespace FreeX.Core.IO;

internal static partial class XlsxWorksheetDrawingObjectWriter
{
    private static void HidePictureSnapshotCellText(XElement shape, XNamespace drawing)
    {
        foreach (var properties in shape.Descendants(drawing + "rPr"))
        {
            var fill = properties.Element(drawing + "solidFill");
            if (fill is null)
            {
                fill = new XElement(drawing + "solidFill", new XElement(drawing + "srgbClr", new XAttribute("val", "000000")));
                properties.Add(fill);
            }
            var color = fill.Elements().FirstOrDefault();
            color?.Elements(drawing + "alpha").Remove();
            color?.Add(new XElement(drawing + "alpha", new XAttribute("val", "0")));
        }
    }

    private static IEnumerable<XElement> ToPictureSnapshotConditionalGraphics(
        PictureCellSnapshot cell, long x, long y, long width, long height, Func<long> nextId,
        XNamespace spreadsheet, XNamespace drawing, bool isRightToLeft)
    {
        const double emuPerPixel = 9525;
        var pixelWidth = width / emuPerPixel;
        var pixelHeight = height / emuPerPixel;

        XElement Shape(string name, XElement geometry, XElement fill, XElement? line = null,
            long? shapeX = null, long? shapeY = null, long? shapeWidth = null, long? shapeHeight = null)
        {
            return new XElement(spreadsheet + "sp",
                new XElement(spreadsheet + "nvSpPr",
                    new XElement(spreadsheet + "cNvPr", new XAttribute("id", nextId()), new XAttribute("name", name)),
                    new XElement(spreadsheet + "cNvSpPr")),
                new XElement(spreadsheet + "spPr",
                    new XElement(drawing + "xfrm",
                        new XElement(drawing + "off", new XAttribute("x", shapeX ?? x), new XAttribute("y", shapeY ?? y)),
                        new XElement(drawing + "ext", new XAttribute("cx", shapeWidth ?? width), new XAttribute("cy", shapeHeight ?? height))),
                    geometry, fill, line ?? new XElement(drawing + "ln", new XElement(drawing + "noFill"))));
        }

        XElement Solid(byte r, byte g, byte b, int alpha = 100000) =>
            new(drawing + "solidFill", new XElement(drawing + "srgbClr",
                new XAttribute("val", $"{r:X2}{g:X2}{b:X2}"),
                alpha == 100000 ? null : new XElement(drawing + "alpha", new XAttribute("val", alpha))));

        XElement PathGeometry(IReadOnlyList<LayoutPoint> points, bool closed)
        {
            long Coordinate(double value) => (long)Math.Round(value * emuPerPixel);
            XElement Point(LayoutPoint point) => new(drawing + "pt",
                new XAttribute("x", Coordinate(point.X)), new XAttribute("y", Coordinate(point.Y)));
            var path = new XElement(drawing + "path", new XAttribute("w", width), new XAttribute("h", height),
                new XElement(drawing + "moveTo", Point(points[0])));
            foreach (var point in points.Skip(1))
                path.Add(new XElement(drawing + "lnTo", Point(point)));
            if (closed) path.Add(new XElement(drawing + "close"));
            else path.SetAttributeValue("fill", "none");
            return new XElement(drawing + "custGeom", new XElement(drawing + "avLst"),
                new XElement(drawing + "gdLst"), new XElement(drawing + "ahLst"),
                new XElement(drawing + "cxnLst"), new XElement(drawing + "rect",
                    new XAttribute("l", "0"), new XAttribute("t", "0"), new XAttribute("r", "r"), new XAttribute("b", "b")),
                new XElement(drawing + "pathLst", path));
        }

        XElement? Stroke(byte r, byte g, byte b, double pixels) => new(drawing + "ln",
            new XAttribute("w", Math.Max(1L, (long)(pixels * emuPerPixel))), Solid(r, g, b));

        if (cell.ConditionalDataBar is { } bar)
        {
            var innerWidth = Math.Max(0, pixelWidth - 4);
            var innerHeight = Math.Max(0, pixelHeight - 6);
            var start = Math.Clamp(bar.StartFraction, 0, 1);
            var end = Math.Clamp(bar.EndFraction, start, 1);
            var left = 2 + start * innerWidth;
            var right = 2 + end * innerWidth;
            if (right > left && innerHeight > 0)
            {
                var color = bar.FillColor;
                XElement fill;
                if (bar.Gradient)
                {
                    var reverse = bar.IsNegative ^ bar.IsRightToLeft;
                    XElement Stop(int pos, int alpha) => new(drawing + "gs", new XAttribute("pos", pos),
                        new XElement(drawing + "srgbClr", new XAttribute("val", $"{color.R:X2}{color.G:X2}{color.B:X2}"),
                            new XElement(drawing + "alpha", new XAttribute("val", alpha))));
                    fill = new XElement(drawing + "gradFill",
                        new XElement(drawing + "gsLst", Stop(0, reverse ? 100000 : 35000), Stop(100000, reverse ? 35000 : 100000)),
                        new XElement(drawing + "lin", new XAttribute("ang", 0), new XAttribute("scaled", "1")));
                }
                else fill = Solid(color.R, color.G, color.B);
                var border = bar.BorderColor ?? color;
                var rectangle = new XElement(drawing + "prstGeom", new XAttribute("prst", "rect"), new XElement(drawing + "avLst"));
                yield return Shape("Conditional data bar", rectangle, fill,
                    bar.Border ? Stroke(border.R, border.G, border.B, 0.75) : null,
                    x + (long)Math.Round(left * emuPerPixel), y + (long)(3 * emuPerPixel),
                    (long)Math.Round((right - left) * emuPerPixel), (long)Math.Round(innerHeight * emuPerPixel));
            }
            if (bar.AxisFraction is > 0 and < 1 && innerHeight > 0)
            {
                var axis = bar.AxisColor ?? new RgbColor(0, 0, 0);
                var axisX = 2 + bar.AxisFraction * innerWidth;
                yield return Shape("Conditional data bar axis", PathGeometry([new(axisX, 3), new(axisX, 3 + innerHeight)], false),
                    new XElement(drawing + "noFill"), Stroke(axis.R, axis.G, axis.B, 1));
            }
        }

        if (cell.ConditionalIcon is not { } icon) yield break;
        var layout = ConditionalIconCellLayoutPlanner.CalculateCellLayout(0, 0, pixelWidth, pixelHeight, icon.ShowValue, isRightToLeft);
        if (layout.IconSize <= 0) yield break;
        var hex = ConditionalIconGlyphResolver.ResolveIconColor(icon.Style, icon.IconIndex, icon.IconCount);
        var red = byte.Parse(hex.AsSpan(1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        var green = byte.Parse(hex.AsSpan(3, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        var blue = byte.Parse(hex.AsSpan(5, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        var glyphs = ConditionalIconGlyphGeometry.Build(ConditionalIconGlyphResolver.ResolveGlyphKind(icon.Style),
            icon.IconIndex, icon.IconCount, layout.IconLeft, layout.IconTop, layout.IconSize, layout.IconSize,
            ConditionalIconGlyphResolver.IsAlternateGlyphVariant(icon.Style));

        foreach (var glyph in glyphs)
        {
            var fill = glyph.Fill switch
            {
                CfGlyphFill.Icon => Solid(red, green, blue),
                CfGlyphFill.White => Solid(255, 255, 255),
                _ => new XElement(drawing + "noFill")
            };
            var line = glyph.Stroke switch
            {
                CfGlyphStroke.Outline => Stroke(96, 96, 96, 0.75),
                CfGlyphStroke.WhiteThin => Stroke(255, 255, 255, 1.2),
                CfGlyphStroke.WhiteMedium => Stroke(255, 255, 255, 1.4),
                _ => null
            };
            IReadOnlyList<LayoutPoint> points = glyph.Kind switch
            {
                CfGlyphPrimitiveKind.Ellipse => Enumerable.Range(0, 33).Select(i =>
                    new LayoutPoint(glyph.Center.X + glyph.RadiusX * Math.Cos(i * Math.PI / 16),
                        glyph.Center.Y + glyph.RadiusY * Math.Sin(i * Math.PI / 16))).ToArray(),
                CfGlyphPrimitiveKind.Box => [new(glyph.Rect.Left, glyph.Rect.Top), new(glyph.Rect.Right, glyph.Rect.Top),
                    new(glyph.Rect.Right, glyph.Rect.Bottom), new(glyph.Rect.Left, glyph.Rect.Bottom)],
                CfGlyphPrimitiveKind.Pie => ConditionalIconGlyphGeometry.FlattenPie(glyph),
                CfGlyphPrimitiveKind.StarFillFraction => ConditionalIconGlyphGeometry.ClipStarFill(glyph),
                _ => glyph.Points
            };
            var closed = glyph.Kind is not (CfGlyphPrimitiveKind.Line or CfGlyphPrimitiveKind.Polyline);
            if (points.Count >= (closed ? 3 : 2))
                yield return Shape("Conditional icon", PathGeometry(points, closed), fill, line);
            if (glyph.Kind == CfGlyphPrimitiveKind.StarFillFraction && glyph.Points.Count >= 3)
                yield return Shape("Conditional icon outline", PathGeometry(glyph.Points, true), new XElement(drawing + "noFill"),
                    Stroke(96, 96, 96, 0.75));
        }
    }
}
