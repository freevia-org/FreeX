using System.Globalization;
using System.Runtime.CompilerServices;
using System.Xml.Linq;

namespace FreeX.Core.IO;

/// <summary>
/// The cNvPr id that tells a drawing object apart from the others in its drawing part. A file can
/// give two objects the same id; the first one (in document order) keeps it, and each later one
/// gets the next id not used in the part. The reader gives the loaded objects these ids and the save
/// writes the kept anchors with them, so an object can always be found by its id.
/// </summary>
internal static class XlsxDrawingObjectIds
{
    private static readonly XNamespace SpreadsheetDrawingNs = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
    private static readonly XNamespace MarkupCompatibilityNs = "http://schemas.openxmlformats.org/markup-compatibility/2006";
    private static readonly ConditionalWeakTable<XDocument, Dictionary<XElement, int>> ByDocument = new();

    /// <summary>The id of the first cNvPr in <paramref name="element"/> (the anchor's or member's own).</summary>
    public static int? Of(XElement element) =>
        element.Name == SpreadsheetDrawingNs + "cNvPr"
            ? OfProperties(element)
            : element.Descendants(SpreadsheetDrawingNs + "cNvPr").FirstOrDefault() is { } properties ? OfProperties(properties) : null;

    /// <summary>Writes each object's id into a copy of a source anchor (see <see cref="Of"/>).</summary>
    public static void Apply(XElement source, XElement copy)
    {
        var sourceProperties = source.DescendantsAndSelf(SpreadsheetDrawingNs + "cNvPr").ToList();
        var copyProperties = copy.DescendantsAndSelf(SpreadsheetDrawingNs + "cNvPr").ToList();
        if (sourceProperties.Count != copyProperties.Count)
            return;

        for (var index = 0; index < sourceProperties.Count; index++)
        {
            if (OfProperties(sourceProperties[index]) is { } id &&
                Raw(copyProperties[index]) != id)
            {
                copyProperties[index].SetAttributeValue("id", id.ToString(CultureInfo.InvariantCulture));
            }
        }
    }

    private static int? OfProperties(XElement properties)
    {
        if (properties.Document is not { } document)
            return Raw(properties);

        var ids = ByDocument.GetValue(document, Resolve);
        return ids.TryGetValue(properties, out var id) ? id : Raw(properties);
    }

    private static Dictionary<XElement, int> Resolve(XDocument document)
    {
        // The fallback copy Excel writes for an object only some readers know (a slicer, for example)
        // repeats the object's id; it is the same object, so it keeps that id as written.
        var all = document.Descendants(SpreadsheetDrawingNs + "cNvPr")
            .Where(properties => !properties.Ancestors(MarkupCompatibilityNs + "Fallback").Any())
            .ToList();
        var used = new HashSet<int>();
        var next = all.Select(Raw).OfType<int>().DefaultIfEmpty(0).Max() + 1;
        var result = new Dictionary<XElement, int>();
        foreach (var properties in all)
        {
            if (Raw(properties) is { } id && used.Add(id))
            {
                result[properties] = id;
                continue;
            }

            if (Raw(properties) is null)
                continue;

            while (!used.Add(next))
                next++;
            result[properties] = next++;
        }

        return result;
    }

    private static int? Raw(XElement properties) =>
        int.TryParse(properties.Attribute("id")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) && id > 0
            ? id
            : null;
}
