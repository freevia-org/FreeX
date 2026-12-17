using System.Globalization;
using System.IO.Compression;
using System.Xml.Linq;

namespace FreeX.Core.IO;

/// <summary>Maps OLE compatibility wrappers to top-level DrawingML stack positions.</summary>
internal sealed class XlsxOleObjectStacking
{
    private static readonly XNamespace SheetNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace RelNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace DrawingNs = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
    private static readonly XNamespace CompatNs = "http://schemas.microsoft.com/office/drawing/2010/main";
    private readonly Dictionary<uint, int> _positions;
    private readonly bool _canReorder;

    private XlsxOleObjectStacking(Dictionary<uint, int> positions, bool canReorder) =>
        (_positions, _canReorder) = (positions, canReorder);

    public (int Position, bool CanReorder) Find(uint? shapeId) =>
        shapeId is { } id && _positions.TryGetValue(id, out var position)
            ? (position, _canReorder) : (-1, false);

    public static XlsxOleObjectStacking Load(
        ZipArchive archive, XElement worksheetRoot, Func<string, string?> resolveRelationship,
        XlsxWorksheetDrawingPackageParts? loadedParts)
    {
        var positions = new Dictionary<uint, int>();
        var id = (string?)worksheetRoot.Element(SheetNs + "drawing")?.Attribute(RelNs + "id");
        var path = id is null ? null : resolveRelationship(id);
        if (path is null || archive.GetEntry(path) is not { } entry)
            return new(positions, false);
        try
        {
            var drawing = XlsxPackageXmlEditor.LoadXml(entry);
            if (drawing.Root?.Name != DrawingNs + "wsDr")
                return new(positions, false);
            var oleElements = XlsxFormControlMapper.EnumerateDescendantsThroughAlternateContent(
                worksheetRoot.Element(SheetNs + "oleObjects") ?? new XElement(SheetNs + "oleObjects"),
                SheetNs + "oleObject").ToArray();
            var parsedIds = oleElements.Select(e => uint.TryParse((string?)e.Attribute("shapeId"),
                NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? (uint?)n : null).ToArray();
            var oleIds = parsedIds.Where(n => n.HasValue).Select(n => n!.Value).ToHashSet();
            var anchors = drawing.Root.Elements().Where(IsAnchor).ToArray();
            var names = new HashSet<string>(StringComparer.Ordinal);
            var canReorder = oleIds.Count > 0 && oleIds.Count == parsedIds.Length &&
                drawing.Root.Elements().All(e => IsAnchor(e) || e.Name == DrawingNs + "extLst");
            foreach (var oleId in oleIds)
            {
                try
                {
                    var anchor = XlsxOleDrawingAnchor.FindAnchor(drawing, oleId);
                    var index = anchor is null ? -1 : Array.IndexOf(anchors, anchor);
                    if (index < 0 || !IsSimpleShapeOrPicture(anchor!))
                        canReorder = false;
                    else
                        positions.Add(oleId, index);
                }
                catch (InvalidDataException) { canReorder = false; }
            }
            for (var index = 0; index < anchors.Length; index++)
            {
                if (positions.ContainsValue(index))
                    continue;
                var anchor = anchors[index];
                if (!IsSimpleShapeOrPicture(anchor) ||
                    anchor.Descendants(CompatNs + "compatExt").Any() ||
                    string.IsNullOrWhiteSpace((string?)anchor.Descendants(DrawingNs + "cNvPr").Single().Attribute("name")) ||
                    (string?)anchor.Descendants(DrawingNs + "cNvPr").Single().Attribute("name") is not { } name ||
                    !names.Add(name))
                    canReorder = false;
            }
            // Some otherwise simple shapes/pictures cannot be materialized by the
            // ordinary drawing reader. Such anchors cannot participate in a safe reorder.
            if (loadedParts is null)
                canReorder = false;
            else
            {
                var loadedIndexes = loadedParts.PictureParts.Select(p => p.DrawingOrderIndex)
                    .Concat(loadedParts.TextBoxParts.Select(p => p.DrawingOrderIndex))
                    .Concat(loadedParts.ShapeParts.Select(p => p.DrawingOrderIndex)).ToArray();
                if (loadedParts.ChartParts.Count != 0 || loadedIndexes.Length != anchors.Length - positions.Count ||
                    loadedIndexes.Distinct().Count() != loadedIndexes.Length ||
                    loadedIndexes.Any(i => i < 0 || i >= anchors.Length || positions.ContainsValue(i)))
                    canReorder = false;
            }
            return new(positions, canReorder);
        }
        catch (Exception ex) when (ex is System.Xml.XmlException or IOException)
        {
            return new(positions, false);
        }
    }

    /// <summary>Hide verified OLE wrappers from ordinary shape/picture readers without shifting anchor indexes.</summary>
    public static void HideOleWrappers(XDocument drawing, XDocument worksheet)
    {
        if (worksheet.Root is null)
            return;
        var ids = worksheet.Root.Descendants(SheetNs + "oleObject")
            .Select(e => uint.TryParse((string?)e.Attribute("shapeId"), NumberStyles.None, CultureInfo.InvariantCulture, out var n)
                ? (uint?)n : null).Where(n => n.HasValue).Select(n => n!.Value).Distinct();
        foreach (var id in ids)
        {
            try
            {
                if (XlsxOleDrawingAnchor.FindAnchor(drawing, id) is { } anchor)
                    anchor.Elements().Where(e => e.Name == DrawingNs + "sp" || e.Name == DrawingNs + "pic").Remove();
            }
            catch (InvalidDataException) { /* Ambiguous wrappers remain untouched. */ }
        }
    }

    private static bool IsAnchor(XElement e) => e.Name == DrawingNs + "twoCellAnchor" ||
        e.Name == DrawingNs + "oneCellAnchor" || e.Name == DrawingNs + "absoluteAnchor";

    private static bool IsSimpleShapeOrPicture(XElement anchor)
    {
        var properties = anchor.Descendants(DrawingNs + "cNvPr").ToArray();
        if (properties.Length != 1)
            return false;
        var parent = properties[0].Parent;
        return parent?.Name == DrawingNs + "nvSpPr" && parent.Parent?.Name == DrawingNs + "sp" && parent.Parent.Parent == anchor ||
               parent?.Name == DrawingNs + "nvPicPr" && parent.Parent?.Name == DrawingNs + "pic" && parent.Parent.Parent == anchor;
    }
}
