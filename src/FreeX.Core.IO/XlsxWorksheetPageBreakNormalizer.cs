using System.Globalization;
using System.Xml.Linq;

namespace FreeX.Core.IO;

internal static class XlsxWorksheetPageBreakNormalizer
{
    private static readonly XNamespace WorksheetNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const int MaxBreaks = 1024;
    private static readonly HashSet<string> PageBreaksAttributes = ["count", "manualBreakCount"];
    private static readonly HashSet<string> BreakAttributes = ["id", "min", "max", "man", "pt"];

    public static bool NormalizeElement(XElement pageBreaks)
    {
        var changed = false;
        changed |= XlsxXmlNormalizationHelpers.RemoveUnknownAttributes(pageBreaks, PageBreaksAttributes);
        changed |= RemoveUnexpectedChildren(pageBreaks);

        foreach (var breakElement in pageBreaks.Elements(WorksheetNs + "brk").ToList())
            changed |= NormalizeBreakElement(breakElement);

        // Excel ignores a break whose id is lower than the one before it, so a break added after
        // the existing ones (or moved down past one) was dropped when the file was opened.
        changed |= SortBreaksById(pageBreaks);

        // Checked in Excel: an .xlsx or .xlsb with 1,025 row breaks does not open; 1,024 does.
        foreach (var extra in pageBreaks.Elements(WorksheetNs + "brk").Skip(MaxBreaks).ToList())
        {
            extra.Remove();
            changed = true;
        }

        var breakCount = pageBreaks.Elements(WorksheetNs + "brk").Count();
        var manualBreakCount = pageBreaks
            .Elements(WorksheetNs + "brk")
            .Count(element => element.Attribute("man")?.Value is "1" or "true");

        changed |= XlsxXmlNormalizationHelpers.SetAttributeIfChanged(pageBreaks, "count", breakCount.ToString(CultureInfo.InvariantCulture));
        changed |= XlsxXmlNormalizationHelpers.SetAttributeIfChanged(pageBreaks, "manualBreakCount", manualBreakCount.ToString(CultureInfo.InvariantCulture));
        return changed;
    }

    public static bool NormalizeWorksheetRoot(XElement worksheetRoot)
    {
        var changed = false;
        if (worksheetRoot.Element(WorksheetNs + "rowBreaks") is { } rowBreaks)
            changed |= NormalizeElement(rowBreaks);
        if (worksheetRoot.Element(WorksheetNs + "colBreaks") is { } columnBreaks)
            changed |= NormalizeElement(columnBreaks);
        return changed;
    }

    private static bool NormalizeBreakElement(XElement breakElement)
    {
        var normalizedId = XlsxXmlNormalizationHelpers.NormalizeUnsignedIntOrNull(breakElement.Attribute("id")?.Value);
        if (normalizedId is null)
        {
            breakElement.Remove();
            return true;
        }

        var changed = false;
        changed |= XlsxXmlNormalizationHelpers.RemoveUnknownAttributes(breakElement, BreakAttributes);
        changed |= XlsxXmlNormalizationHelpers.SetAttributeIfChanged(breakElement, "id", normalizedId);
        changed |= XlsxXmlNormalizationHelpers.NormalizeAttribute(breakElement, "min", XlsxXmlNormalizationHelpers.NormalizeUnsignedIntOrNull);
        changed |= XlsxXmlNormalizationHelpers.NormalizeAttribute(breakElement, "max", XlsxXmlNormalizationHelpers.NormalizeUnsignedIntOrNull);
        changed |= XlsxXmlNormalizationHelpers.NormalizeAttribute(breakElement, "man", XlsxXmlNormalizationHelpers.NormalizeBoolean);
        changed |= XlsxXmlNormalizationHelpers.NormalizeAttribute(breakElement, "pt", XlsxXmlNormalizationHelpers.NormalizeBoolean);
        return changed;
    }

    private static bool SortBreaksById(XElement pageBreaks)
    {
        var breaks = pageBreaks.Elements(WorksheetNs + "brk").ToList();
        var sorted = breaks
            .OrderBy(element => ulong.TryParse(element.Attribute("id")?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : ulong.MaxValue)
            .ToList();
        if (breaks.SequenceEqual(sorted))
            return false;

        foreach (var element in breaks)
            element.Remove();
        pageBreaks.Add(sorted);
        return true;
    }

    private static bool RemoveUnexpectedChildren(XElement pageBreaks)
    {
        var changed = false;
        foreach (var child in pageBreaks.Elements().ToList())
        {
            if (child.Name == WorksheetNs + "brk")
                continue;

            child.Remove();
            changed = true;
        }

        return changed;
    }

}
