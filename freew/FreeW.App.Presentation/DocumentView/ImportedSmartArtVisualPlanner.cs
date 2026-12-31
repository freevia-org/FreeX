using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using Free.Shared.Drawing;
using FreeW.Core.Model;
using Free.Shared.Opc;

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
            using var reader = XmlReader.Create(input, SecureXmlReaderSettings.Create(8_000_000));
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
            var custom = properties?.Element(A + "custGeom");
            if (properties is null || xfrm is null || !PlainTransform(xfrm)
                || (preset is null) == (custom is null)
                || properties.Elements().Any(e => e.Name != A + "xfrm" && e.Name != A + "prstGeom" && e.Name != A + "custGeom"
                    && e.Name != A + "solidFill" && e.Name != A + "gradFill" && e.Name != A + "noFill" && e.Name != A + "ln" && e.Name != A + "effectLst")
                || properties.Element(A + "effectLst")?.HasElements == true
                || !Number(off, "x", out var x) || !Number(off, "y", out var y)
                || !Number(size, "cx", out var w) || !Number(size, "cy", out var h) || w <= 0 || h <= 0)
                return false;
            DrawingObjectFillPlan? gradient = null;
            string fill;
            var fillOpacity = 1d;
            var noFill = properties.Element(A + "noFill") is not null;
            if (noFill)
            {
                if (properties.Element(A + "solidFill") is not null || properties.Element(A + "gradFill") is not null)
                    return false;
                fill = "#000000";
            }
            else if (properties.Element(A + "gradFill") is { } gradientElement)
            {
                if (properties.Element(A + "solidFill") is not null
                    || !TryGradient(gradientElement, theme, out gradient, out fillOpacity)) return false;
                fill = gradient!.GradientStops[0].ColorHex;
            }
            else if (!SolidFillColor(properties.Element(A + "solidFill"), theme, out fill, out fillOpacity)) return false;

            var line = properties.Element(A + "ln");
            var border = "#000000";
            var thickness = 0d;
            var borderOpacity = 1d;
            string? borderDash = null;
            if (line is not null && line.Element(A + "noFill") is null)
            {
                var dash = (string?)line.Element(A + "prstDash")?.Attribute("val") ?? "solid";
                if (!SolidFillColor(line.Element(A + "solidFill"), theme, out border, out borderOpacity)
                    || line.Elements().Any(e => e.Name != A + "solidFill" && e.Name != A + "prstDash")
                    || dash != "solid" && DrawingLineDashPlanner.GetSegments(dash) is null)
                    return false;
                if (dash != "solid") borderDash = dash;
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
            if (formats.Any(f => f?.Attribute("b")?.Value is not (null or "0" or "1" or "true" or "false")
                || f?.Attribute("i")?.Value is not (null or "0" or "1" or "true" or "false")
                || f?.Attribute("u")?.Value is not (null or "none" or "sng")
                || f?.Attribute("strike")?.Value is not (null or "noStrike" or "sngStrike")
                || f?.Attribute("baseline") is not null || f?.Attribute("spc") is not null
                || f?.Attribute("cap") is not null))
                return false;
            var format = formats.FirstOrDefault();
            static XElement WithoutEmphasis(XElement? value)
            {
                var copy = value is null ? new XElement(A + "rPr") : new XElement(value);
                copy.Attribute("b")?.Remove();
                copy.Attribute("i")?.Remove();
                copy.Attribute("sz")?.Remove();
                copy.Attribute("u")?.Remove();
                copy.Attribute("strike")?.Remove();
                copy.Element(A + "solidFill")?.Remove();
                copy.Element(A + "latin")?.Remove();
                return copy;
            }
            if (formats.Skip(1).Any(f => !XNode.DeepEquals(WithoutEmphasis(f), WithoutEmphasis(format)))) return false;
            var text = string.Join("\n", paragraphs.Select(p => string.Concat(p.Elements(A + "r")
                .Select(r => r.Element(A + "t")?.Value ?? string.Empty))));
            var emphasis = new List<SmartArtLabelEmphasis>();
            var baseFontSize = Number(format, "sz", out var baseSize) && baseSize > 0 ? baseSize : 1100;
            var defaultTextColor = "#000000";
            if (shape.Element(Dsp + "style")?.Element(A + "fontRef") is { } defaultFont
                && !Color(defaultFont, theme, out defaultTextColor)) return false;
            var offset = 0;
            foreach (var paragraph in paragraphs)
            {
                foreach (var run in paragraph.Elements(A + "r"))
                {
                    var length = (run.Element(A + "t")?.Value ?? string.Empty).Length;
                    var propertiesForRun = run.Element(A + "rPr");
                    var runColor = defaultTextColor;
                    if (propertiesForRun?.Element(A + "solidFill") is { } runFill
                        && !Color(runFill, theme, out runColor)) return false;
                    var runSize = Number(propertiesForRun, "sz", out var runSizeValue) && runSizeValue > 0 ? runSizeValue : 1100;
                    if (length > 0) emphasis.Add(new(offset, length,
                        propertiesForRun?.Attribute("b")?.Value is "1" or "true",
                        propertiesForRun?.Attribute("i")?.Value is "1" or "true", runColor,
                        runSize / baseFontSize, propertiesForRun?.Element(A + "latin")?.Attribute("typeface")?.Value,
                        propertiesForRun?.Attribute("u")?.Value == "sng",
                        propertiesForRun?.Attribute("strike")?.Value == "sngStrike"));
                    offset += length;
                }
                offset++;
            }
            var mixedEmphasis = SmartArtLabelDirection.ContainsRtl(text) || emphasis.Any(e => e.Underline || e.Strike)
                || emphasis.Select(e => (e.Bold, e.Italic, e.ColorHex, e.FontScale, e.FontFamilyName)).Distinct().Skip(1).Any();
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
            double radius = 0;
            IReadOnlyList<SmartArtLayoutPoint> polygon = [];
            CustomShapePathFigure? customPath = null;
            if (preset is not null)
            {
                if (!TryPreset(preset, left, top, boxWidth, boxHeight, out radius, out polygon)) return false;
            }
            else if (!TryCustom(custom!, left, top, boxWidth, boxHeight, out customPath)) return false;
            var index = visuals.Count;
            visuals.Add(new SmartArtNodeVisualPlan(text, 0, index, fill, textColor, border, thickness,
                radius, 0, 0, 0, border,
                fontSize, format?.Element(A + "latin")?.Attribute("typeface")?.Value)
            {
                FillGradient = gradient,
                NoFill = noFill,
                FillOpacity = fillOpacity,
                BorderOpacity = borderOpacity,
                BorderDashStyle = borderDash,
                Bold = format?.Attribute("b")?.Value is "1" or "true",
                Italic = format?.Attribute("i")?.Value is "1" or "true",
                LabelEmphasis = mixedEmphasis ? emphasis : []
            });
            boxes.Add(new SmartArtLayoutNodeGeometry(index, left, top, boxWidth, boxHeight, polygon) { CustomPath = customPath });
        }

        if (boxes.Count == 0) return false;
        nodes = visuals;
        geometry = new SmartArtLayoutGeometryPlan(SmartArtLayoutGeometryKind.BasicList, boxes, [], width, height);
        return true;
    }

    private static bool TryGradient(XElement element, DocumentTheme? theme, out DrawingObjectFillPlan? gradient, out double opacity)
    {
        gradient = null;
        opacity = 1;
        var linear = element.Element(A + "lin");
        var stops = element.Element(A + "gsLst")?.Elements(A + "gs").ToList();
        if (linear is null || stops is not { Count: >= 2 and <= 256 }
            || element.Elements().Any(e => e.Name != A + "lin" && e.Name != A + "gsLst" && e.Name != A + "tileRect")
            || element.Attribute("flip")?.Value is { } flip && flip != "none"
            || element.Element(A + "tileRect")?.Attributes().Any(a => a.Value != "0") == true
            || !int.TryParse(linear.Attribute("ang")?.Value ?? "0", NumberStyles.Integer, CultureInfo.InvariantCulture, out var angle))
            return false;
        var parsed = new List<DrawingObjectGradientStopPlan>();
        foreach (var stop in stops)
        {
            if (!int.TryParse(stop.Attribute("pos")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var position)
                || position is < 0 or > 100000 || (parsed.Count > 0 && position < parsed[^1].Position)
                || !SolidFillColor(stop, theme, out var color, out var stopOpacity)) return false;
            parsed.Add(new(position, color) { Opacity = stopOpacity });
        }
        // Keep uniform alpha on the brush; varying alpha belongs to individual stops.
        if (parsed.All(stop => stop.Opacity == parsed[0].Opacity))
        {
            opacity = parsed[0].Opacity;
            parsed = parsed.Select(stop => stop with { Opacity = 1 }).ToList();
        }
        gradient = new DrawingObjectFillPlan(DrawingObjectFillKind.Gradient, null, angle, parsed, null, null, null);
        return true;
    }

    private static bool TryCustom(XElement custom, double x, double y, double w, double h,
        out CustomShapePathFigure? figure)
    {
        figure = null;
        var paths = custom.Element(A + "pathLst")?.Elements(A + "path").ToList();
        if (paths is not { Count: 1 } || !Number(paths[0], "w", out var pw) || !Number(paths[0], "h", out var ph)
            || pw <= 0 || ph <= 0 || paths[0].Attribute("fill")?.Value is { } fill && fill != "norm"
            || paths[0].Attribute("stroke")?.Value is "0" or "false")
            return false;

        var commands = paths[0].Elements().ToList();
        if (commands.Count is < 3 or > 512 || commands[0].Name != A + "moveTo"
            || commands[^1].Name != A + "close")
            return false;

        var segments = new List<CustomShapePathCommand>();
        CustomShapePathPoint? start = null;
        CustomShapePathPoint current = default;
        CustomShapePathPoint Project(double px, double py) => new(x + px / pw * w, y + py / ph * h);
        bool ReadPoint(XElement element, out CustomShapePathPoint point)
        {
            point = new(0, 0);
            if (!Number(element, "x", out var px) || !Number(element, "y", out var py)) return false;
            point = Project(px, py);
            return double.IsFinite(point.X) && double.IsFinite(point.Y);
        }

        foreach (var command in commands)
        {
            var vertices = command.Elements(A + "pt").ToList();
            if (vertices.Count != command.Elements().Count()) return false;
            if (command.Name == A + "moveTo" || command.Name == A + "lnTo")
            {
                if ((command.Name == A + "moveTo") != (start is null)
                    || vertices.Count != 1 || !ReadPoint(vertices[0], out var point)) return false;
                if (start is null) start = point;
                else segments.Add(new(CustomShapePathCommandKind.LineTo, point));
                current = point;
            }
            else if (command.Name == A + "arcTo")
            {
                if (start is null || vertices.Count != 0
                    || !Number(command, "wR", out var rx) || !Number(command, "hR", out var ry)
                    || !Number(command, "stAng", out var startAngle) || !Number(command, "swAng", out var sweep)
                    || rx <= 0 || ry <= 0 || Math.Abs(sweep) > 21600000)
                    return false;

                // DrawingML angles are polar angles in 1/60000 degrees. Convert them
                // to ellipse parameters before constructing cubic segments.
                double Parameter(double angle) => Math.Atan2(rx * Math.Sin(angle), ry * Math.Cos(angle));
                const double unitsToRadians = Math.PI / (180 * 60000);
                var angle = startAngle * unitsToRadians;
                var total = sweep * unitsToRadians;
                var steps = (int)Math.Ceiling(Math.Abs(total) / (Math.PI / 2));
                var parameter = Parameter(angle);
                var sourceX = (current.X - x) / w * pw;
                var sourceY = (current.Y - y) / h * ph;
                var centerX = sourceX - rx * Math.Cos(parameter);
                var centerY = sourceY - ry * Math.Sin(parameter);
                for (var step = 1; step <= steps; step++)
                {
                    var next = Parameter(angle + total * step / steps);
                    var delta = next - parameter;
                    if (total > 0 && delta < 0) delta += 2 * Math.PI;
                    if (total < 0 && delta > 0) delta -= 2 * Math.PI;
                    var k = 4d / 3 * Math.Tan(delta / 4);
                    var end = Project(centerX + rx * Math.Cos(next), centerY + ry * Math.Sin(next));
                    var c1 = Project(centerX + rx * (Math.Cos(parameter) - k * Math.Sin(parameter)),
                        centerY + ry * (Math.Sin(parameter) + k * Math.Cos(parameter)));
                    var c2 = Project(centerX + rx * (Math.Cos(next) + k * Math.Sin(next)),
                        centerY + ry * (Math.Sin(next) - k * Math.Cos(next)));
                    if (!double.IsFinite(end.X) || !double.IsFinite(end.Y)
                        || !double.IsFinite(c1.X) || !double.IsFinite(c1.Y)
                        || !double.IsFinite(c2.X) || !double.IsFinite(c2.Y)) return false;
                    segments.Add(new(CustomShapePathCommandKind.CubicBezierTo, end, c1, c2));
                    current = end;
                    parameter = next;
                }
            }
            else if (command.Name == A + "cubicBezTo" || command.Name == A + "quadBezTo")
            {
                var cubic = command.Name == A + "cubicBezTo";
                if (start is null || vertices.Count != (cubic ? 3 : 2)
                    || !ReadPoint(vertices[0], out var c1) || !ReadPoint(vertices[1], out var c2))
                    return false;
                var end = c2;
                if (cubic && !ReadPoint(vertices[2], out end)) return false;
                if (!cubic)
                {
                    c2 = new(end.X + 2d / 3 * (c1.X - end.X), end.Y + 2d / 3 * (c1.Y - end.Y));
                    c1 = new(current.X + 2d / 3 * (c1.X - current.X), current.Y + 2d / 3 * (c1.Y - current.Y));
                }
                if (!double.IsFinite(c1.X) || !double.IsFinite(c1.Y) || !double.IsFinite(c2.X) || !double.IsFinite(c2.Y)) return false;
                segments.Add(new(CustomShapePathCommandKind.CubicBezierTo, end, c1, c2));
                current = end;
            }
            else if (command != commands[^1] || command.Name != A + "close" || vertices.Count != 0)
                return false;
        }
        if (start is null || segments.Count < 2) return false;
        figure = new(start.Value, segments, true);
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
            case "rtTriangle" when Only():
                polygon = Points((0, 0), (w, h), (0, h));
                return true;
            case "hexagon" when Only("adj"):
                var hexInset = Math.Clamp(Math.Min(w, h) * Guide("adj", 0.25), 0, w / 2);
                polygon = Points((hexInset, 0), (w - hexInset, 0), (w, h / 2),
                    (w - hexInset, h), (hexInset, h), (0, h / 2));
                return true;
            case "octagon" when Only("adj"):
                var corner = Math.Clamp(Math.Min(w, h) * Guide("adj", 0.29289), 0, Math.Min(w, h) / 2);
                polygon = Points((corner, 0), (w - corner, 0), (w, corner), (w, h - corner),
                    (w - corner, h), (corner, h), (0, h - corner), (0, corner));
                return true;
            case "plus" when Only("adj"):
                var arm = Math.Clamp(Math.Min(w, h) * Guide("adj", 0.25), 0, Math.Min(w, h) / 2);
                var x1 = w / 2 - arm;
                var x2 = w / 2 + arm;
                var y1 = h / 2 - arm;
                var y2 = h / 2 + arm;
                polygon = Points((x1, 0), (x2, 0), (x2, y1), (w, y1), (w, y2), (x2, y2),
                    (x2, h), (x1, h), (x1, y2), (0, y2), (0, y1), (x1, y1));
                return true;
            case "parallelogram" when Only("adj"):
            case "trapezoid" when Only("adj"):
                // DrawingML measures the slant against the shorter side, bounded by half the width.
                var slant = Math.Clamp(Math.Min(w, h) * Math.Clamp(Guide("adj", 0.25), 0, 1), 0, w / 2);
                polygon = kind == "parallelogram"
                    ? Points((slant, 0), (w, 0), (w - slant, h), (0, h))
                    : Points((slant, 0), (w - slant, 0), (w, h), (0, h));
                return true;
            case "chevron" when Only("adj"):
                var inset = Math.Min(w, h) * Math.Clamp(Guide("adj", 0.5), 0, 1);
                polygon = Points((0, 0), (w - inset, 0), (w, h / 2), (w - inset, h), (0, h), (inset, h / 2));
                return true;
            case "rightArrow" or "leftArrow" or "upArrow" or "downArrow" or "leftRightArrow" or "upDownArrow"
                when Only("adj1", "adj2"):
                var vertical = kind is "upArrow" or "downArrow" or "upDownArrow";
                var doubleHead = kind is "leftRightArrow" or "upDownArrow";
                var length = vertical ? h : w;
                var breadth = vertical ? w : h;
                var shaft = Math.Clamp(Guide("adj1", 0.5), 0, 1);
                var head = Math.Clamp(Math.Min(w, h) * Guide("adj2", 0.5), 0, length / (doubleHead ? 2 : 1));
                var shoulder = breadth * (1 - shaft) / 2;
                (double X, double Y)[] arrow = doubleHead
                    ? [(0, breadth / 2), (head, 0), (head, shoulder), (length - head, shoulder),
                        (length - head, 0), (length, breadth / 2), (length - head, breadth),
                        (length - head, breadth - shoulder), (head, breadth - shoulder), (head, breadth)]
                    : [(0, shoulder), (length - head, shoulder), (length - head, 0), (length, breadth / 2),
                        (length - head, breadth), (length - head, breadth - shoulder), (0, breadth - shoulder)];
                polygon = arrow.Select(p => kind switch
                {
                    "leftArrow" => new SmartArtLayoutPoint(x + length - p.X, y + p.Y),
                    "upArrow" => new SmartArtLayoutPoint(x + p.Y, y + length - p.X),
                    "downArrow" or "upDownArrow" => new SmartArtLayoutPoint(x + p.Y, y + p.X),
                    _ => new SmartArtLayoutPoint(x + p.X, y + p.Y)
                }).ToList();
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

    private static bool SolidFillColor(XElement? fill, DocumentTheme? theme, out string hex, out double opacity)
    {
        hex = string.Empty;
        opacity = 1;
        if (fill?.Elements().ToList() is not { Count: 1 } colors) return false;
        var color = colors[0];
        var opaque = new XElement(fill);
        var copy = opaque.Elements().Single();
        foreach (var transform in color.Elements())
        {
            if (transform.Name != A + "alpha" && transform.Name != A + "alphaMod" && transform.Name != A + "alphaOff")
                continue;
            if (transform.HasElements || !int.TryParse(transform.Attribute("val")?.Value, NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out var raw)) return false;
            var amount = raw / 100000d;
            opacity = Math.Clamp(transform.Name == A + "alpha" ? amount
                : transform.Name == A + "alphaMod" ? opacity * amount : opacity + amount, 0, 1);
        }
        copy.Elements().Where(e => e.Name == A + "alpha" || e.Name == A + "alphaMod" || e.Name == A + "alphaOff").Remove();
        return Color(opaque, theme, out hex);
    }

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
            else if (transform.Name == A + "sat")
                resolved = DrawingMlColorTransform.SetSaturation(resolved, amount);
            else if (transform.Name == A + "satOff")
                resolved = DrawingMlColorTransform.OffsetSaturation(resolved, amount);
            else if (transform.Name == A + "hueMod")
                resolved = DrawingMlColorTransform.ApplyHue(resolved, amount);
            else if (transform.Name == A + "hue" || transform.Name == A + "hueOff")
                resolved = DrawingMlColorTransform.SetOrOffsetHue(resolved, raw / 21600000d, transform.Name == A + "hueOff");
            else if (transform.Name.Namespace == A && transform.Name.LocalName is
                "red" or "redMod" or "redOff" or "green" or "greenMod" or "greenOff" or "blue" or "blueMod" or "blueOff")
            {
                var name = transform.Name.LocalName;
                var channel = name.StartsWith("red", StringComparison.Ordinal) ? 0
                    : name.StartsWith("green", StringComparison.Ordinal) ? 1 : 2;
                resolved = DrawingMlColorTransform.TransformChannel(resolved, channel, amount,
                    name.EndsWith("Mod", StringComparison.Ordinal), name.EndsWith("Off", StringComparison.Ordinal));
            }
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
