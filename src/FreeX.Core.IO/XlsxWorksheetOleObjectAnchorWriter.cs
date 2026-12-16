using System.Globalization;
using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using FreeX.Core.Model;

namespace FreeX.Core.IO;

/// <summary>Updates the geometry of preserved OLE objects without rebuilding their package graph.</summary>
internal static class XlsxWorksheetOleObjectAnchorWriter
{
    private static readonly XNamespace SheetNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace DrawingNs = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
    private static readonly XNamespace RelNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace PackageRelNs = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace VmlNs = "urn:schemas-microsoft-com:vml";
    private static readonly XNamespace ExcelVmlNs = "urn:schemas-microsoft-com:office:excel";
    private const long EmusPerPixel = 9525;
    private const decimal PointsPerPixel = 0.75m;
    private static readonly Regex StyleValue = new(
        @"^(\s*)([-+]?(?:\d+(?:\.\d*)?|\.\d+))(pt|px)(\s*)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static void Save(
        ZipArchive archive, string worksheetPath, XElement worksheetRoot, XDocument worksheetRels,
        OleObjectModel item, Sheet sheet)
    {
        if (item.ShapeId is not { } shapeId || item.Anchor is not { } anchor)
            throw new InvalidDataException("The OLE object has no source shape or anchor.");
        var id = shapeId.ToString(CultureInfo.InvariantCulture);
        var objects = worksheetRoot.Element(SheetNs + "oleObjects")?.Descendants(SheetNs + "oleObject")
            .Where(element => (string?)element.Attribute("shapeId") == id).ToArray() ?? [];
        if (objects.Length == 0)
            throw new InvalidDataException("The OLE object could not be located for its anchor update.");

        var anchors = objects.SelectMany(element => element.Elements(SheetNs + "objectPr"))
            .SelectMany(element => element.Elements(SheetNs + "anchor")).ToArray();
        foreach (var xmlAnchor in anchors)
        {
            if (XlsxFormControlMapper.ReadAnchorOffsets(xmlAnchor) is null ||
                new[] { xmlAnchor.Element(SheetNs + "from"), xmlAnchor.Element(SheetNs + "to") }
                    .Any(marker => marker is null || new[] { "col", "colOff", "row", "rowOff" }
                        .Any(name => marker.Element(DrawingNs + name) is null)))
                throw new InvalidDataException("The OLE object has an unsupported worksheet anchor.");
        }

        // A modern compatibility wrapper can coexist with objectPr and VML.
        // Keep its markers aligned with the worksheet anchor as well.
        var foundDrawing = XlsxOleDrawingAnchor.UpdateGeometry(
            archive, worksheetPath, worksheetRoot, worksheetRels, shapeId, anchor);

        var markerId = (string?)worksheetRoot.Element(SheetNs + "legacyDrawing")?.Attribute(RelNs + "id");
        var markerRel = worksheetRels.Root?.Elements(PackageRelNs + "Relationship")
            .FirstOrDefault(element => (string?)element.Attribute("Id") == markerId);
        var vmlTarget = (string?)markerRel?.Attribute("Target");
        var vmlPath = vmlTarget is null ? null : XlsxPackagePath.ResolveRelationshipTarget(worksheetPath, vmlTarget);
        var foundVml = false;
        if (markerId is not null)
        {
            if (vmlPath is null || archive.GetEntry(vmlPath) is not { } entry)
                throw new InvalidDataException("The OLE object's legacy drawing could not be resolved.");
            var vml = XlsxPackageXmlEditor.LoadXml(entry);
            var shape = vml.Descendants(VmlNs + "shape").FirstOrDefault(element =>
                (string?)element.Attribute("id") == "_x0000_s" + id);
            if (shape is not null)
            {
                foundVml = true;
                var vmlAnchor = shape.Element(ExcelVmlNs + "ClientData")?.Element(ExcelVmlNs + "Anchor");
                var old = XlsxFormControlMapper.ParseVmlAnchor(vmlAnchor?.Value);
                if (old is null)
                    throw new InvalidDataException("The OLE object's legacy anchor is unsupported.");
                if (old != anchor)
                {
                    if (shape.Ancestors(VmlNs + "group").Any() ||
                        !IsPixelPoint(anchor.From) || !IsPixelPoint(anchor.To) ||
                        !TryUpdateStyle(shape, sheet, old, anchor, out var style))
                        throw new InvalidDataException("This legacy OLE drawing cannot safely represent the requested anchor change.");

                    var privatePath = XlsxWorksheetOleObjectWriter.EnsurePrivateVmlPart(
                        archive, worksheetPath, worksheetRels, markerId, vmlPath);
                    shape.SetAttributeValue("style", style);
                    vmlAnchor!.Value = FormatVmlAnchor(anchor);
                    XlsxPackageXmlEditor.ReplaceXml(archive, privatePath, vml);
                }
            }
        }
        if (anchors.Length == 0 && !foundVml && !foundDrawing)
            throw new InvalidDataException("The OLE object has no supported anchor to update.");

        foreach (var xmlAnchor in anchors)
        {
            SetMarker(xmlAnchor.Element(SheetNs + "from")!, anchor.From);
            SetMarker(xmlAnchor.Element(SheetNs + "to")!, anchor.To);
        }
    }

    private static bool IsPixelPoint(DrawingAnchorPoint point) =>
        point.ColumnOffsetEmu >= 0 && point.RowOffsetEmu >= 0 &&
        point.ColumnOffsetEmu % EmusPerPixel == 0 && point.RowOffsetEmu % EmusPerPixel == 0;

    private static string FormatVmlAnchor(DrawingAnchorRange anchor) => string.Join(", ",
        new long[] { anchor.From.Column, anchor.From.ColumnOffsetEmu / EmusPerPixel,
            anchor.From.Row, anchor.From.RowOffsetEmu / EmusPerPixel,
            anchor.To.Column, anchor.To.ColumnOffsetEmu / EmusPerPixel,
            anchor.To.Row, anchor.To.RowOffsetEmu / EmusPerPixel });

    private static void SetMarker(XElement marker, DrawingAnchorPoint point)
    {
        marker.Element(DrawingNs + "col")!.Value = point.Column.ToString(CultureInfo.InvariantCulture);
        marker.Element(DrawingNs + "colOff")!.Value = point.ColumnOffsetEmu.ToString(CultureInfo.InvariantCulture);
        marker.Element(DrawingNs + "row")!.Value = point.Row.ToString(CultureInfo.InvariantCulture);
        marker.Element(DrawingNs + "rowOff")!.Value = point.RowOffsetEmu.ToString(CultureInfo.InvariantCulture);
    }

    private static bool TryUpdateStyle(
        XElement shape, Sheet sheet, DrawingAnchorRange old, DrawingAnchorRange next, out string? style)
    {
        style = null;
        if ((string?)shape.Attribute("style") is not { } original ||
            !TryPointDelta(sheet, old.From, next.From, out var fromX, out var fromY) ||
            !TryPointDelta(sheet, old.To, next.To, out var toX, out var toY))
            return false;
        var parts = original.Split(';');
        var deltas = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase)
        {
            ["margin-left"] = fromX,
            ["margin-top"] = fromY,
            ["width"] = toX - fromX,
            ["height"] = toY - fromY,
        };
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < parts.Length; index++)
        {
            var colon = parts[index].IndexOf(':');
            if (colon < 0)
                continue;
            var name = parts[index][..colon].Trim();
            if (name.Equals("rotation", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("flip", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("left", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("top", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("mso-position-", StringComparison.OrdinalIgnoreCase))
                return false;
            if (!deltas.TryGetValue(name, out var delta))
                continue;
            var match = StyleValue.Match(parts[index][(colon + 1)..]);
            if (!seen.Add(name) || !match.Success ||
                !decimal.TryParse(match.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
                return false;
            var unit = match.Groups[3].Value;
            value += delta * (unit.Equals("pt", StringComparison.OrdinalIgnoreCase) ? PointsPerPixel : 1m);
            if ((name.Equals("width", StringComparison.OrdinalIgnoreCase) || name.Equals("height", StringComparison.OrdinalIgnoreCase)) && value <= 0)
                return false;
            parts[index] = parts[index][..(colon + 1)] + match.Groups[1].Value +
                value.ToString("0.##########", CultureInfo.InvariantCulture) + unit + match.Groups[4].Value;
        }
        if (seen.Count != deltas.Count)
            return false;
        style = string.Join(';', parts);
        return true;
    }

    // Measure only the span between markers. Hidden rows and columns contribute
    // zero, using the same worksheet metrics as the drawing geometry writer.
    private static bool TryPointDelta(
        Sheet sheet, DrawingAnchorPoint old, DrawingAnchorPoint next, out decimal x, out decimal y)
    {
        x = y = 0;
        if (old.Column >= CellAddress.MaxCol || next.Column >= CellAddress.MaxCol ||
            old.Row >= CellAddress.MaxRow || next.Row >= CellAddress.MaxRow ||
            old.ColumnOffsetEmu < 0 || old.RowOffsetEmu < 0)
            return false;

        var firstColumn = Math.Min(old.Column, next.Column);
        var firstRow = Math.Min(old.Row, next.Row);
        var columnSpan = WorksheetMetricSpanCalculator.SumColumnPixels(
            sheet, firstColumn + 1, Math.Max(old.Column, next.Column) - firstColumn);
        var rowSpan = WorksheetMetricSpanCalculator.SumRowPixels(
            sheet, firstRow + 1, Math.Max(old.Row, next.Row) - firstRow);
        if (!double.IsFinite(columnSpan) || !double.IsFinite(rowSpan) ||
            columnSpan < 0 || rowSpan < 0 || columnSpan > 1e12 || rowSpan > 1e12)
            return false;

        var columnPixels = (decimal)Math.Round(columnSpan, 8, MidpointRounding.AwayFromZero);
        var rowPixels = (decimal)Math.Round(rowSpan, 8, MidpointRounding.AwayFromZero);
        x = (next.Column < old.Column ? -columnPixels : columnPixels) +
            ((decimal)next.ColumnOffsetEmu - old.ColumnOffsetEmu) / EmusPerPixel;
        y = (next.Row < old.Row ? -rowPixels : rowPixels) +
            ((decimal)next.RowOffsetEmu - old.RowOffsetEmu) / EmusPerPixel;
        return true;
    }
}
