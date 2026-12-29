using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using Free.Shared.Drawing;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.DocumentView;

/// <summary>Projects self-contained, flat DrawingML shapes into the common screen/PDF layout.</summary>
internal static class ImportedSmartArtVisualPlanner
{
    private static readonly XNamespace Dsp = "http://schemas.microsoft.com/office/drawing/2008/diagram";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";

    public static bool TryBuild(SmartArt art, DocumentTheme? theme,
        out IReadOnlyList<SmartArtNodeVisualPlan> nodes, out SmartArtLayoutGeometryPlan? geometry)
    {
        nodes = [];
        geometry = null;
        if (art.ImportedDrawing is not { } cache || cache.Signature != art.DrawingSignature())
            return false;

        XDocument xml;
        try
        {
            using var input = new StringReader(cache.DrawingXml);
            using var reader = XmlReader.Create(input, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 8_000_000
            });
            xml = XDocument.Load(reader);
        }
        catch (XmlException) { return false; }

        var tree = xml.Root?.Name == Dsp + "drawing" ? xml.Root.Element(Dsp + "spTree") : null;
        var transform = tree?.Element(Dsp + "grpSpPr")?.Element(A + "xfrm");
        var origin = transform?.Element(A + "chOff");
        var extent = transform?.Element(A + "chExt");
        if (tree is null || transform is null || !PlainTransform(transform)
            || !Number(origin, "x", out var ox) || !Number(origin, "y", out var oy)
            || !Number(extent, "cx", out var ew) || !Number(extent, "cy", out var eh)
            || ew <= 0 || eh <= 0 || art.WidthPt <= 0 || art.HeightPt <= 0)
            return false;

        var width = art.WidthPt * 96 / 72;
        var height = art.HeightPt * 96 / 72;
        var visuals = new List<SmartArtNodeVisualPlan>();
        var boxes = new List<SmartArtLayoutNodeGeometry>();
        foreach (var shape in tree.Elements())
        {
            if (shape.Name == Dsp + "nvGrpSpPr" || shape.Name == Dsp + "grpSpPr") continue;
            if (shape.Name != Dsp + "sp") return false;
            var properties = shape.Element(Dsp + "spPr");
            var xfrm = properties?.Element(A + "xfrm");
            var off = xfrm?.Element(A + "off");
            var size = xfrm?.Element(A + "ext");
            var preset = properties?.Element(A + "prstGeom");
            if (properties is null || xfrm is null || !PlainTransform(xfrm)
                || preset is null
                || properties.Elements().Any(e => e.Name != A + "xfrm" && e.Name != A + "prstGeom"
                    && e.Name != A + "solidFill" && e.Name != A + "ln" && e.Name != A + "effectLst")
                || properties.Element(A + "effectLst")?.HasElements == true
                || !Number(off, "x", out var x) || !Number(off, "y", out var y)
                || !Number(size, "cx", out var w) || !Number(size, "cy", out var h) || w <= 0 || h <= 0
                || !Color(properties.Element(A + "solidFill"), theme, out var fill))
                return false;

            var line = properties.Element(A + "ln");
            var border = "#000000";
            var thickness = 0d;
            if (line is not null && line.Element(A + "noFill") is null)
            {
                if (!Color(line.Element(A + "solidFill"), theme, out border)
                    || line.Elements().Any(e => e.Name != A + "solidFill" && e.Name != A + "prstDash")
                    || (line.Element(A + "prstDash")?.Attribute("val")?.Value ?? "solid") != "solid")
                    return false;
                thickness = Number(line, "w", out var lw) ? lw / 9525 : 1;
            }

            var body = shape.Element(Dsp + "txBody");
            if (body?.Element(A + "bodyPr")?.Attribute("anchor")?.Value is { } anchor && anchor != "ctr")
                return false;
            var paragraphs = body?.Elements(A + "p").ToList() ?? [];
            if (paragraphs.Any(p => (p.Element(A + "pPr")?.Attribute("algn")?.Value ?? "ctr") != "ctr"
                || p.Elements().Any(e => e.Name != A + "pPr" && e.Name != A + "r" && e.Name != A + "endParaRPr")))
                return false;
            var runs = paragraphs.SelectMany(p => p.Elements(A + "r")).ToList();
            var formats = runs.Select(r => r.Element(A + "rPr")).ToList();
            if (formats.Any(f => f?.Attribute("b")?.Value is "1" or "true" || f?.Attribute("i")?.Value is "1" or "true"
                || f?.Attribute("u") is not null || f?.Attribute("strike") is not null
                || f?.Attribute("baseline") is not null || f?.Attribute("spc") is not null
                || f?.Attribute("cap") is not null))
                return false;
            var format = formats.FirstOrDefault();
            if (formats.Skip(1).Any(f => !XNode.DeepEquals(f, format))) return false;
            var text = string.Join("\n", paragraphs.Select(p => string.Concat(p.Elements(A + "r")
                .Select(r => r.Element(A + "t")?.Value ?? string.Empty))));
            var textColor = "#000000";
            var textFill = format?.Element(A + "solidFill");
            if (textFill is not null && !Color(textFill, theme, out textColor)) return false;
            if (textFill is null && shape.Element(Dsp + "style")?.Element(A + "fontRef") is { } fontRef
                && !Color(fontRef, theme, out textColor)) return false;
            var fontSize = Number(format, "sz", out var sz) && sz > 0 ? sz * 0.01 * 96 / 72 : 11 * 96 / 72;
            var boxWidth = w / ew * width;
            var boxHeight = h / eh * height;
            var left = (x - ox) / ew * width;
            var top = (y - oy) / eh * height;
            if (!TryPreset(preset, left, top, boxWidth, boxHeight, out var radius, out var polygon))
                return false;
            var index = visuals.Count;
            visuals.Add(new SmartArtNodeVisualPlan(text, 0, index, fill, textColor, border, thickness,
                radius, 0, 0, 0, border,
                fontSize, format?.Element(A + "latin")?.Attribute("typeface")?.Value));
            boxes.Add(new SmartArtLayoutNodeGeometry(index, left, top, boxWidth, boxHeight, polygon));
        }

        if (boxes.Count == 0) return false;
        nodes = visuals;
        geometry = new SmartArtLayoutGeometryPlan(SmartArtLayoutGeometryKind.BasicList, boxes, [], width, height);
        return true;
    }

    private static bool TryPreset(XElement preset, double x, double y, double w, double h,
        out double radius, out IReadOnlyList<SmartArtLayoutPoint> polygon)
    {
        radius = 0;
        polygon = [];
        var kind = preset.Attribute("prst")?.Value;
        var guides = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var guide in preset.Element(A + "avLst")?.Elements() ?? [])
        {
            var name = guide.Attribute("name")?.Value;
            var formula = guide.Attribute("fmla")?.Value;
            if (guide.Name != A + "gd" || name is null || formula is null
                || !formula.StartsWith("val ", StringComparison.Ordinal)
                || !int.TryParse(formula[4..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
                || !guides.TryAdd(name, value / 100000d))
                return false;
        }
        bool Only(params string[] allowed) => guides.Keys.All(allowed.Contains);
        double Guide(string name, double fallback) => guides.TryGetValue(name, out var value) ? value : fallback;
        List<SmartArtLayoutPoint> Points(params (double X, double Y)[] points) =>
            points.Select(p => new SmartArtLayoutPoint(x + p.X, y + p.Y)).ToList();

        switch (kind)
        {
            case "rect" when Only():
                return true;
            case "roundRect" when Only("adj"):
                radius = Math.Min(w, h) * Math.Clamp(Guide("adj", 1d / 6), 0, 0.5);
                return true;
            case "ellipse" when Only():
                polygon = Enumerable.Range(0, 64).Select(i =>
                {
                    var angle = 2 * Math.PI * i / 64;
                    return new SmartArtLayoutPoint(x + w * (1 + Math.Cos(angle)) / 2,
                        y + h * (1 + Math.Sin(angle)) / 2);
                }).ToList();
                return true;
            case "triangle" when Only("adj"):
                polygon = Points((w * Math.Clamp(Guide("adj", 0.5), 0, 1), 0), (w, h), (0, h));
                return true;
            case "diamond" when Only():
                polygon = Points((w / 2, 0), (w, h / 2), (w / 2, h), (0, h / 2));
                return true;
            case "chevron" when Only("adj"):
                var inset = Math.Min(w, h) * Math.Clamp(Guide("adj", 0.5), 0, 1);
                polygon = Points((0, 0), (w - inset, 0), (w, h / 2), (w - inset, h), (0, h), (inset, h / 2));
                return true;
            case "rightArrow" when Only("adj1", "adj2"):
                var shaft = Math.Clamp(Guide("adj1", 0.5), 0, 1);
                var head = Math.Min(w, h) * Math.Clamp(Guide("adj2", 0.5), 0, 1);
                var shoulder = h * (1 - shaft) / 2;
                polygon = Points((0, shoulder), (w - head, shoulder), (w - head, 0), (w, h / 2),
                    (w - head, h), (w - head, h - shoulder), (0, h - shoulder));
                return true;
            default:
                return false;
        }
    }

    private static bool PlainTransform(XElement element) =>
        element.Attribute("rot") is null && element.Attribute("flipH") is null && element.Attribute("flipV") is null;

    private static bool Number(XElement? element, string name, out double value) =>
        double.TryParse(element?.Attribute(name)?.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out value)
        && double.IsFinite(value);

    private static bool Color(XElement? fill, DocumentTheme? theme, out string hex)
    {
        hex = string.Empty;
        var colors = fill?.Elements().ToList();
        var color = colors is { Count: 1 } ? colors[0] : null;
        if (color is null) return false;
        var value = color.Attribute("val")?.Value;
        if (color.Name == A + "schemeClr")
        {
            var scheme = (theme ?? DocumentTheme.Default).ColorScheme;
            value = value switch
            {
                "dk1" or "tx1" => scheme.Dark1, "lt1" or "bg1" => scheme.Light1,
                "dk2" or "tx2" => scheme.Dark2, "lt2" or "bg2" => scheme.Light2,
                "accent1" => scheme.Accent1, "accent2" => scheme.Accent2, "accent3" => scheme.Accent3,
                "accent4" => scheme.Accent4, "accent5" => scheme.Accent5, "accent6" => scheme.Accent6,
                "hlink" => scheme.Hyperlink, "folHlink" => scheme.FollowedHyperlink, _ => null
            };
        }
        else if (color.Name != A + "srgbClr") return false;
        if (value is not { Length: 6 } || !DrawingMlRgbColor.TryParseHexRgb(value, out var resolved)) return false;
        // DrawingML applies color transforms in document order. Reject unsupported operations
        // rather than displaying an opaque or otherwise misleading cached drawing.
        foreach (var transform in color.Elements())
        {
            if (!int.TryParse(transform.Attribute("val")?.Value, NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out var raw) || transform.HasElements)
                return false;
            var amount = raw / 100000d;
            if (transform.Name == A + "lumMod")
                resolved = DrawingMlColorTransform.ApplyLuminance(resolved, amount, 0);
            else if (transform.Name == A + "lumOff")
                resolved = DrawingMlColorTransform.ApplyLuminance(resolved, 1, amount);
            else if (transform.Name == A + "lum")
                resolved = DrawingMlColorTransform.ApplyLuminance(resolved, 0, amount);
            else if (transform.Name == A + "satMod")
                resolved = DrawingMlColorTransform.ApplySaturation(resolved, amount);
            else if (transform.Name == A + "hueMod")
                resolved = DrawingMlColorTransform.ApplyHue(resolved, amount);
            else if (transform.Name == A + "tint")
                resolved = DrawingMlColorTransform.ApplyTint(resolved, amount);
            else if (transform.Name == A + "shade")
                resolved = DrawingMlColorTransform.ApplyShade(resolved, amount);
            else if ((transform.Name != A + "alpha" && transform.Name != A + "alphaMod") || raw != 100000)
                return false;
        }
        hex = resolved.ToString();
        return true;
    }
}
