using System.IO.Compression;
using System.Xml.Linq;
using FreeX.Core.Model;

namespace FreeX.Core.IO;

/// <summary>
/// Writes a chart sheet the package does not already hold as one (a chart sheet read from .xls,
/// or a copy of one made in FreeX) as a chart sheet part. ClosedXML writes every sheet as a
/// worksheet, so such a sheet was saved as a worksheet holding the chart, where Excel shows a
/// grid around it. The worksheet's drawing, which already has the chart at an absolute anchor,
/// becomes the chart sheet's drawing, as in a chart sheet Excel saves.
/// </summary>
internal static class XlsxChartsheetPartWriter
{
    private static readonly XNamespace MainNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace RelNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace PackageRelNs = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace ContentTypesNs = "http://schemas.openxmlformats.org/package/2006/content-types";
    private static readonly XNamespace DrawingNs = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
    private const string WorksheetRelationshipType = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet";
    private const string ChartsheetRelationshipType = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/chartsheet";
    private const string DrawingRelationshipType = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/drawing";
    private const string ChartsheetContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.chartsheet+xml";

    public static void Apply(Stream package, Workbook workbook)
    {
        if (!workbook.Sheets.Any(sheet => sheet.IsChartsheet && sheet.Charts.Count > 0))
            return;

        package.Position = 0;
        using var archive = new ZipArchive(package, ZipArchiveMode.Update, leaveOpen: true);
        if (archive.GetEntry("xl/workbook.xml") is not { } workbookEntry ||
            archive.GetEntry("xl/_rels/workbook.xml.rels") is not { } relsEntry ||
            archive.GetEntry("[Content_Types].xml") is not { } contentTypesEntry)
        {
            return;
        }

        var workbookXml = XlsxPackageXmlEditor.LoadXml(workbookEntry);
        var relsXml = XlsxPackageXmlEditor.LoadXml(relsEntry);
        var contentTypes = XlsxPackageXmlEditor.LoadXml(contentTypesEntry);
        var changed = false;
        foreach (var sheetElement in workbookXml.Root?.Element(MainNs + "sheets")?.Elements(MainNs + "sheet") ?? [])
        {
            var name = sheetElement.Attribute("name")?.Value;
            var relationshipId = sheetElement.Attribute(RelNs + "id")?.Value;
            if (name is null || relationshipId is null ||
                workbook.GetSheet(name) is not { IsChartsheet: true, Charts.Count: > 0 } sheet)
            {
                continue;
            }

            var relationship = relsXml.Root?.Elements(PackageRelNs + "Relationship")
                .FirstOrDefault(element => element.Attribute("Id")?.Value == relationshipId);
            if (relationship is null ||
                !string.Equals(relationship.Attribute("Type")?.Value, WorksheetRelationshipType, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var worksheetPath = XlsxPackagePath.NormalizeWorkbookTarget(relationship.Attribute("Target")!.Value);
            if (ConvertWorksheet(archive, worksheetPath, sheet) is not { } chartsheetPath)
                continue;

            relationship.SetAttributeValue("Type", ChartsheetRelationshipType);
            relationship.SetAttributeValue("Target", "/" + chartsheetPath);
            foreach (var overrideElement in contentTypes.Root?.Elements(ContentTypesNs + "Override").ToList() ?? [])
            {
                if (string.Equals(overrideElement.Attribute("PartName")?.Value, "/" + worksheetPath, StringComparison.OrdinalIgnoreCase))
                    overrideElement.Remove();
            }

            contentTypes.Root!.Add(new XElement(ContentTypesNs + "Override",
                new XAttribute("PartName", "/" + chartsheetPath),
                new XAttribute("ContentType", ChartsheetContentType)));
            changed = true;
        }

        if (!changed)
            return;
        XlsxPackageXmlEditor.ReplaceXml(archive, "xl/_rels/workbook.xml.rels", relsXml);
        XlsxPackageXmlEditor.ReplaceXml(archive, "[Content_Types].xml", contentTypes);
    }

    // The chart sheet part that replaces the worksheet, or null to leave the worksheet as it is.
    private static string? ConvertWorksheet(ZipArchive archive, string worksheetPath, Sheet sheet)
    {
        var worksheetRelsPath = XlsxPackagePath.GetRelationshipPartPath(worksheetPath);
        if (archive.GetEntry(worksheetPath) is not { } worksheetEntry ||
            archive.GetEntry(worksheetRelsPath) is not { } worksheetRelsEntry)
        {
            return null;
        }

        var worksheetRels = XlsxPackageXmlEditor.LoadXml(worksheetRelsEntry);
        var drawings = worksheetRels.Root?.Elements(PackageRelNs + "Relationship")
            .Where(element => string.Equals(element.Attribute("Type")?.Value, DrawingRelationshipType, StringComparison.OrdinalIgnoreCase))
            .ToList() ?? [];
        // Only the chart's own drawing can go along: a worksheet with anything else related to
        // it (comments, a table...) has more than a chart sheet can hold, and is left as it is.
        if (drawings.Count != 1 || worksheetRels.Root!.Elements(PackageRelNs + "Relationship").Count() != 1)
            return null;

        var drawingPath = XlsxPackagePath.ResolveRelationshipTarget(worksheetPath, drawings[0].Attribute("Target")!.Value);
        if (archive.GetEntry(drawingPath) is not { } drawingEntry)
            return null;
        var drawing = XlsxPackageXmlEditor.LoadXml(drawingEntry);
        var anchors = drawing.Root?.Elements().ToList() ?? [];
        if (anchors.Count != 1 || anchors[0].Name != DrawingNs + "absoluteAnchor")
            return null;

        var worksheet = XlsxPackageXmlEditor.LoadXml(worksheetEntry);
        var sheetView = new XElement(MainNs + "sheetView");
        if (worksheet.Root?.Element(MainNs + "sheetViews")?.Element(MainNs + "sheetView")?.Attribute("tabSelected") is { } tabSelected)
            sheetView.Add(new XAttribute(tabSelected));
        sheetView.Add(new XAttribute("workbookViewId", "0"), new XAttribute("zoomToFit", "1"));
        var sheetPr = new XElement(MainNs + "sheetPr");
        if (worksheet.Root?.Element(MainNs + "sheetPr")?.Element(MainNs + "tabColor") is { } tabColor)
            sheetPr.Add(new XElement(tabColor));

        var chartsheetPath = NextChartsheetPath(archive);
        var chartsheet = new XDocument(
            new XDeclaration("1.0", "UTF-8", "yes"),
            new XElement(MainNs + "chartsheet",
                new XAttribute(XNamespace.Xmlns + "r", RelNs),
                sheetPr,
                new XElement(MainNs + "sheetViews", sheetView),
                worksheet.Root?.Element(MainNs + "pageMargins") is { } margins
                    ? new XElement(margins)
                    : new XElement(MainNs + "pageMargins",
                        new XAttribute("left", "0.7"), new XAttribute("right", "0.7"),
                        new XAttribute("top", "0.75"), new XAttribute("bottom", "0.75"),
                        new XAttribute("header", "0.3"), new XAttribute("footer", "0.3")),
                new XElement(MainNs + "drawing", new XAttribute(RelNs + "id", "rId1"))));
        var chartsheetRels = new XDocument(
            new XDeclaration("1.0", "UTF-8", "yes"),
            new XElement(PackageRelNs + "Relationships",
                new XElement(PackageRelNs + "Relationship",
                    new XAttribute("Id", "rId1"),
                    new XAttribute("Type", DrawingRelationshipType),
                    new XAttribute("Target", "/" + drawingPath))));

        XlsxPackageXmlEditor.ReplaceXml(archive, chartsheetPath, chartsheet);
        XlsxPackageXmlEditor.ReplaceXml(archive, XlsxPackagePath.GetRelationshipPartPath(chartsheetPath), chartsheetRels);
        worksheetEntry.Delete();
        worksheetRelsEntry.Delete();
        return chartsheetPath;
    }

    private static string NextChartsheetPath(ZipArchive archive)
    {
        for (var index = 1; ; index++)
        {
            var path = $"xl/chartsheets/sheet{index}.xml";
            if (archive.GetEntry(path) is null)
                return path;
        }
    }
}
