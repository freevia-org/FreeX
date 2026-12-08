using System.Globalization;
using System.Xml.Linq;
using static FreeW.Core.IO.Ooxml;

namespace FreeW.Core.IO;

public static partial class DocxReader
{
    private static bool IsNativeRichTextHeaderFooterSource(XElement root, string partPath)
        => TryGetNativeHeaderFooterBlocks(root, out var blocks)
            && IsNativeMixedHeaderFooterPayload(root, partPath, blocks);

    // Drawing recognition reuses the exact unbound wrapper boundary; only its independently
    // certified p/table payload may have a different block count. The ordinary route stays p/tbl/p.
    private static bool TryGetNativeHeaderFooterBlocks(XElement root, out XElement[] blocks)
    {
        blocks = root.Elements().ToArray();
        if (blocks.Length != 1 || blocks[0].Name != W + "sdt") return true;
        var children = blocks;
        var wrapper = children[0];
        var properties = wrapper.Element(W + "sdtPr");
        var content = wrapper.Element(W + "sdtContent");
        if (wrapper.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration)
            || wrapper.Elements().Count() != 2 || wrapper.Elements(W + "sdtPr").Count() != 1
            || wrapper.Elements(W + "sdtContent").Count() != 1 || HasNonWhitespaceText(wrapper)
            || properties is null || content is null
            || properties.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration)
            || content.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration)
            || HasNonWhitespaceText(properties) || HasNonWhitespaceText(content))
            return false;

        var allowed = new HashSet<XName> { W + "richText", W + "alias", W + "tag", W + "id", W + "lock" };
        if (properties.Elements(W + "richText").Count() != 1
            || properties.Elements().GroupBy(element => element.Name).Any(group => group.Count() != 1))
            return false;
        foreach (var property in properties.Elements())
        {
            if (!allowed.Contains(property.Name) || property.HasElements || HasNonWhitespaceText(property))
                return false;
            if (property.Name == W + "richText")
            {
                if (property.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration)) return false;
                continue;
            }
            var value = (string?)property.Attribute(W + "val");
            if (string.IsNullOrEmpty(value)
                || property.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration && attribute.Name != W + "val"))
                return false;
            if (property.Name == W + "id" && !int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _))
                return false;
            if (property.Name == W + "lock" && value is not ("unlocked" or "contentLocked" or "sdtLocked" or "sdtContentLocked"))
                return false;
        }

        blocks = content.Elements().ToArray();
        return true;
    }

    private static bool IsNativeMixedHeaderFooterPayload(XElement root, string partPath, XElement[] blocks)
    {
        if (HasNonWhitespaceText(root) || blocks.Length != 3
            || blocks[0].Name != W + "p" || blocks[1].Name != W + "tbl" || blocks[2].Name != W + "p")
            return false;

        // Recognition checks copies; the ordered decoder still receives the complete original
        // source, including its wrapper when one exists.
        var ordinary = new XElement(root.Name, root.Attributes(), blocks.Select(block => new XElement(block)));
        if (!RemoveUnusedNativeRootIgnorable(root, ordinary)) return false;
        if (OrdinaryHeaderFooterSourceReason(ordinary) is not null || HasDuplicateNativeProperties(ordinary)
            || HasUnrepresentedNativeValues(ordinary)
            || !HasCompleteFixedHeaderFooterGrid(blocks[1]))
            return false;
        try
        {
            PreflightOrderedHeaderFooterContainer(root, partPath, new OrderedHeaderFooterSourcePlan(), 0, false);
            return true;
        }
        catch (OrderedHeaderFooterUnsupportedException) { return false; }
    }

    private static bool HasUnrepresentedNativeValues(XElement root)
    {
        foreach (var element in root.Descendants())
        {
            var value = (string?)element.Attribute(W + "val");
            if (element.Name == W + "jc" && value is not ("left" or "center" or "right")
                && !(element.Parent?.Name == W + "pPr" && value == "both")) return true;
            if (element.Name == W + "iCs" || element.Name == W + "highlight" && value == "none"
                || element.Name == W + "tblLook" && element.Attribute(W + "val") is not null)
                return true;
            if (element.Name == W + "vAlign" && value is not ("top" or "center" or "bottom")) return true;
            // These bool-only model fields have no authored-OFF override. Do not lose an explicit
            // reset over inherited ON formatting; the modeled b/i/caps/smallCaps resets stay allowed.
            if (element.Name.Namespace == W && element.Name.LocalName is
                    "bCs" or "dstrike" or "vanish" or "webHidden" or "rtl" or "keepNext" or "keepLines" or "pageBreakBefore"
                && value is not (null or "1" or "true" or "on")) return true;
            if (element.Parent?.Name is { } parent && (parent == W + "tblBorders" || parent == W + "tcBorders"))
            {
                if (value is not ("none" or "nil" or "single" or "dotted" or "dashed" or "double" or "thick" or "wave")
                    || element.Attribute(W + "space") is { Value: not "0" } || element.Attribute(W + "w") is not null
                    || element.Attribute(W + "type") is not null
                    || parent == W + "tcBorders" && element.Name.LocalName is "insideH" or "insideV") return true;
            }
            if (element.Parent?.Name is { } margins && (margins == W + "tblCellMar" || margins == W + "tcMar")
                && ((string?)element.Attribute(W + "type") != "dxa"
                    || !int.TryParse((string?)element.Attribute(W + "w"), NumberStyles.None, CultureInfo.InvariantCulture, out _)
                    || element.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration
                        && attribute.Name != W + "type" && attribute.Name != W + "w"))) return true;
        }
        return false;
    }

    private static bool RemoveUnusedNativeRootIgnorable(XElement source, XElement ordinary)
    {
        XNamespace compatibility = "http://schemas.openxmlformats.org/markup-compatibility/2006";
        var ignorable = source.Attribute(compatibility + "Ignorable");
        if (ignorable is null) return true;
        var prefixes = ignorable.Value.Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        if (prefixes.Length == 0 || prefixes.Distinct(StringComparer.Ordinal).Count() != prefixes.Length) return false;
        foreach (var prefix in prefixes)
        {
            try { System.Xml.XmlConvert.VerifyNCName(prefix); }
            catch (System.Xml.XmlException) { return false; }
            if (prefix is "xml" or "xmlns" || source.Attribute(XNamespace.Xmlns + prefix) is null) return false;
            var ns = source.GetNamespaceOfPrefix(prefix);
            if (ns is null || ns == XNamespace.None || ns == W || ns == R || ns == XNamespace.Xml || ns == compatibility)
                return false;
            // Namespace declarations alone carry no editable payload. Any actual use, including
            // an attribute on the root, keeps the complete story outside this native boundary.
            if (source.DescendantsAndSelf().Any(element => element.Name.Namespace == ns
                || element.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration && attribute.Name.Namespace == ns)))
                return false;
        }
        ordinary.Attribute(compatibility + "Ignorable")!.Remove();
        return true;
    }

    private static bool HasCompleteFixedHeaderFooterGrid(XElement table)
    {
        var properties = table.Elements(W + "tblPr").ToArray();
        var grids = table.Elements(W + "tblGrid").ToArray();
        if (properties.Length != 1 || grids.Length != 1 || table.Descendants(W + "tbl").Any()
            || table.Descendants(W + "gridSpan").Any() || table.Descendants(W + "vMerge").Any()
            || properties[0].Elements(W + "tblLayout").Count() != 1
            || (string?)properties[0].Element(W + "tblLayout")!.Attribute(W + "type") != "fixed"
            || properties[0].Elements(W + "tblW").Count() != 1
            || (string?)properties[0].Element(W + "tblW")!.Attribute(W + "type") != "dxa"
            || !PositiveDxa(properties[0].Element(W + "tblW")!, out var tableWidth))
            return false;
        var columns = grids[0].Elements(W + "gridCol").ToArray();
        // Recognition is deliberately bounded; this does not change general table import limits.
        if (columns.Length is 0 or > 64) return false;
        var widths = new int[columns.Length];
        for (var index = 0; index < columns.Length; index++)
            if (!PositiveDxa(columns[index], out widths[index])) return false;
        if (widths.Sum(width => (long)width) != tableWidth) return false;
        var rows = table.Elements(W + "tr").ToArray();
        if (rows.Length == 0) return false;
        foreach (var row in rows)
        {
            if (row.Elements(W + "trPr").Count() > 1) return false;
            var cells = row.Elements(W + "tc").ToArray();
            if (cells.Length != widths.Length) return false;
            for (var index = 0; index < cells.Length; index++)
            {
                var cellProperties = cells[index].Elements(W + "tcPr").ToArray();
                if (cellProperties.Length != 1 || cellProperties[0].Elements(W + "tcW").Count() != 1
                    || (string?)cellProperties[0].Element(W + "tcW")!.Attribute(W + "type") != "dxa"
                    || !PositiveDxa(cellProperties[0].Element(W + "tcW")!, out var width) || width != widths[index])
                    return false;
            }
        }
        return true;
    }

    private static bool PositiveDxa(XElement element, out int value) =>
        int.TryParse((string?)element.Attribute(W + "w"), NumberStyles.None, CultureInfo.InvariantCulture, out value) && value > 0;

    private static bool HasNonWhitespaceText(XElement element) =>
        element.Nodes().OfType<XText>().Any(text => !string.IsNullOrWhiteSpace(text.Value));

    private static bool HasDuplicateNativeProperties(XElement root)
    {
        var containers = new HashSet<XName>
        {
            W + "pPr", W + "rPr", W + "tblPr", W + "trPr", W + "tcPr",
            W + "tblBorders", W + "tcBorders", W + "tblCellMar", W + "tcMar",
        };
        foreach (var element in root.Descendants())
        {
            if (containers.Contains(element.Name) && element.Elements().GroupBy(child => child.Name).Any(group => group.Count() > 1))
                return true;
            var property = element.Name == W + "p" ? W + "pPr" : element.Name == W + "r" ? W + "rPr" : null;
            if (property is not null && element.Elements(property).Count() > 1) return true;
        }
        return false;
    }
}
