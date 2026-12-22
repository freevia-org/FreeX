using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using Free.Shared.Drawing;

namespace FreeP.Core.Model;

public readonly record struct InkFrame(long X, long Y, long Width, long Height)
{
    public bool IsValid => Width > 0 && Height > 0;
    public static InkFrame FromShape(SlideShape shape) =>
        new(shape.OffsetXEmu, shape.OffsetYEmu, shape.ExtentCxEmu, shape.ExtentCyEmu);
}

/// <summary>Maps the untransformed InkML frame into the current DrawingML shape frame.</summary>
public static class InkShapeCoordinates
{
    private static readonly XNamespace FreePInk = "https://freex.local/freep/ink/2026";

    public static bool TryReadContentFrame(string? rawXml, out InkFrame frame)
    {
        frame = default;
        if (string.IsNullOrWhiteSpace(rawXml)) return false;
        try
        {
            using var reader = XmlReader.Create(new StringReader(rawXml),
                new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
            var root = XElement.Load(reader);
            var transform = root.Elements().FirstOrDefault(e => e.Name.LocalName == "xfrm");
            var off = transform?.Elements().FirstOrDefault(e => e.Name.LocalName == "off");
            var ext = transform?.Elements().FirstOrDefault(e => e.Name.LocalName == "ext");
            if (!ReadLong(off, "x", out var x) || !ReadLong(off, "y", out var y)
                || !ReadLong(ext, "cx", out var width) || !ReadLong(ext, "cy", out var height))
                return false;
            frame = new(x, y, width, height);
            return frame.IsValid;
        }
        catch (XmlException) { return false; }
    }

    public static InkFrame SourceFrame(SlideShape shape, XElement inkRoot)
    {
        if (ReadLong(inkRoot, FreePInk + "sourceX", out var x)
            && ReadLong(inkRoot, FreePInk + "sourceY", out var y)
            && ReadLong(inkRoot, FreePInk + "sourceWidth", out var width)
            && ReadLong(inkRoot, FreePInk + "sourceHeight", out var height)
            && new InkFrame(x, y, width, height) is { IsValid: true } stored)
            return stored;
        return TryReadContentFrame(shape.PreservedObject?.RawXml, out var original)
            ? original : InkFrame.FromShape(shape);
    }

    public static LayoutPoint Transform(LayoutPoint point, InkFrame source, SlideShape shape)
    {
        if (!source.IsValid) return point;
        const double emuPerDip = DrawingMlCoordinateUnits.EmuPerPixel;
        var target = InkFrame.FromShape(shape);
        var x = (point.X - source.X / emuPerDip) * target.Width / source.Width;
        var y = (point.Y - source.Y / emuPerDip) * target.Height / source.Height;
        if (shape.FlipH) x = target.Width / emuPerDip - x;
        if (shape.FlipV) y = target.Height / emuPerDip - y;
        var left = target.X / emuPerDip;
        var top = target.Y / emuPerDip;
        var rotated = SlidePointRotation(left + x, top + y,
            left + target.Width / (2 * emuPerDip), top + target.Height / (2 * emuPerDip), shape.RotationDeg);
        return new(rotated.X, rotated.Y);
    }

    // Keep source coordinates intact in the package; the DrawingML transform owns placement.
    public static byte[] PreparePartForWrite(SlideShape shape, byte[] bytes)
    {
        if (shape.Kind != SlideShapeKind.Ink) return bytes;
        try
        {
            using var stream = new MemoryStream(bytes, writable: false);
            using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
            var doc = XDocument.Load(reader, LoadOptions.PreserveWhitespace);
            var root = doc.Root;
            if (root?.Name != XName.Get("ink", "http://www.w3.org/2003/InkML")) return bytes;
            var source = SourceFrame(shape, root);
            if (!source.IsValid || source == InkFrame.FromShape(shape)
                || root.Attribute(FreePInk + "sourceWidth") is not null)
                return bytes;
            root.SetAttributeValue(FreePInk + "sourceX", source.X);
            root.SetAttributeValue(FreePInk + "sourceY", source.Y);
            root.SetAttributeValue(FreePInk + "sourceWidth", source.Width);
            root.SetAttributeValue(FreePInk + "sourceHeight", source.Height);
            using var output = new MemoryStream();
            using (var writer = XmlWriter.Create(output, new XmlWriterSettings
            {
                Encoding = new System.Text.UTF8Encoding(false),
                OmitXmlDeclaration = doc.Declaration is null,
                CloseOutput = false
            }))
                doc.Save(writer);
            return output.ToArray();
        }
        catch (XmlException) { return bytes; }
    }

    private static bool ReadLong(XElement? element, XName name, out long value) =>
        long.TryParse(element?.Attribute(name)?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);

    private static (double X, double Y) SlidePointRotation(double x, double y, double cx, double cy, double degrees)
    {
        if (!double.IsFinite(degrees) || degrees == 0) return (x, y);
        var radians = degrees * Math.PI / 180;
        var dx = x - cx;
        var dy = y - cy;
        return (cx + dx * Math.Cos(radians) - dy * Math.Sin(radians),
            cy + dx * Math.Sin(radians) + dy * Math.Cos(radians));
    }
}
