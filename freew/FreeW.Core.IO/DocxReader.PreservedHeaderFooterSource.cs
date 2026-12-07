using System.IO.Compression;
using System.Xml.Linq;
using Free.Shared.Opc;
using FreeW.Core.Model;
using static FreeW.Core.IO.Ooxml;

namespace FreeW.Core.IO;

public static partial class DocxReader
{
    private static HeaderFooter ReadSupportedOrPreservedHeaderFooter(XElement root, string partPath,
        ZipArchive archive, TextDocument document, IReadOnlyDictionary<string, string> relationships,
        IReadOnlyDictionary<string, string> hyperlinks, IReadOnlyDictionary<int, ListKind> numbering)
    {
        string? reason = null;
        try
        {
            PreflightOrderedHeaderFooterContainer(root, partPath, new OrderedHeaderFooterSourcePlan(), 0, false);
        }
        catch (OrderedHeaderFooterUnsupportedException error) { reason = error.Reason; }

        reason ??= OrdinaryHeaderFooterSourceReason(root);
        if (reason is null)
            return ReadOrderedHeaderFooter(root, partPath, archive, document, relationships, hyperlinks, numbering);

        return ReadPreservedHeaderFooterSource(root, partPath, archive, document, reason);
    }

    private static HeaderFooter ReadPreservedHeaderFooterSource(XElement root, string partPath,
        ZipArchive archive, TextDocument document, string reason,
        HeaderFooterSourceConstraints retainedConstraints = HeaderFooterSourceConstraints.None)
    {
        var rootName = "/" + partPath.TrimStart('/');
        var overrides = ReadContentTypeOverrides(archive);
        var defaults = ReadContentTypeDefaults(archive);
        // Complete root metadata before the immutable story fingerprint is sealed. A later
        // package-wide capture must neither duplicate this record nor enrich it after sealing.
        var rootRelationships = ReadPreservedRootRelationshipTypes(archive);
        bool Capture(string name) => CapturePreservedPart(archive, document, name, overrides, defaults,
            rootRelationships.DocumentTypeFor(name), rootRelationships.PackageTypes.GetValueOrDefault(name));
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pending = new Stack<string>();
        pending.Push(rootName);
        while (pending.TryPop(out var name))
        {
            if (!names.Add(name)) continue;
            if (!Capture(name))
                throw new InvalidDataException("A preserved header/footer relationship targets a missing package part.");
            var relsName = OpcPathHelper.GetRelationshipPartName(name);
            if (archive.GetEntry(relsName.TrimStart('/')) is null) continue;
            if (!Capture(relsName))
                throw new InvalidDataException("A preserved header/footer relationship part could not be read.");
            names.Add(relsName);
            foreach (var relationship in OpcRelationships.Load(archive, relsName.TrimStart('/')))
            {
                if (relationship.IsExternal) continue;
                var target = OpcPathHelper.ResolveAbsolutePartName(OpcPathHelper.GetPartDirectoryName(name), relationship.Target)
                    ?? throw new InvalidDataException("A preserved header/footer relationship has an invalid target.");
                pending.Push(target);
            }
        }

        var constraints = retainedConstraints;
        if (root.Descendants(W + "numId").Any()) constraints |= HeaderFooterSourceConstraints.NumberingReferences;
        if (root.Descendants().Any(element => element.Name == W + "commentReference"
            || element.Name == W + "commentRangeStart" || element.Name == W + "commentRangeEnd"))
            constraints |= HeaderFooterSourceConstraints.CommentReferences;
        if (names.Any(name => IsGeneratedGlobalPart(name) || DocxWriteOptions.IsMacroPart(name))
            || root.Descendants().Any(element => element.Name == W + "dataBinding"
                || element.Name == W + "bookmarkStart" || element.Name == W + "bookmarkEnd"
                || element.Name == W + "footnoteReference" || element.Name == W + "endnoteReference"
                || element.Name == Wp + "docPr"))
            constraints |= HeaderFooterSourceConstraints.WriterOwnedDependencies;
        var graph = document.Preserved.Parts.Where(part => names.Contains(part.PartName)).ToArray();
        var requiredDefaults = graph.Where(part => part.ContentTypeOverride is null)
            .Select(part => Path.GetExtension(part.PartName).TrimStart('.'))
            .Distinct(StringComparer.OrdinalIgnoreCase).Where(defaults.ContainsKey)
            .ToDictionary(extension => extension, extension => defaults[extension], StringComparer.OrdinalIgnoreCase);
        return HeaderFooter.FromPreservedSource(new HeaderFooterOriginalSource(rootName, reason,
            graph, constraints, isHeader: root.Name == W + "hdr", requiredContentTypeDefaults: requiredDefaults));
    }

    private static bool IsGeneratedGlobalPart(string name) => name.ToLowerInvariant() is
        "/word/document.xml" or "/word/styles.xml" or "/word/numbering.xml" or "/word/settings.xml"
        or "/word/theme/theme1.xml" or "/word/fonttable.xml" or "/word/footnotes.xml" or "/word/endnotes.xml"
        or "/word/comments.xml" or "/word/commentsextended.xml" or "/word/_rels/document.xml.rels"
        or "/docprops/core.xml" or "/docprops/app.xml" or "/docprops/custom.xml" or "/_rels/.rels";

    private sealed record OrdinaryStoryElement(HashSet<XName> Attributes, HashSet<XName> Children);

    private static string? OrdinaryHeaderFooterSourceReason(XElement root)
    {
        // This deliberately small opt-in boundary is not the complete generic paragraph decoder.
        // Controls, fields, drawings, positioning and unknown metadata remain whole source-only stories.
        var rules = new Dictionary<XName, OrdinaryStoryElement>();
        void Add(string name, string attributes = "", string children = "") => rules[W + name] = new(
            attributes.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(value => W + value).ToHashSet(),
            children.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(value => W + value).ToHashSet());
        Add("hdr", children: "p tbl"); Add("ftr", children: "p tbl");
        Add("p", children: "pPr r"); Add("r", children: "rPr t tab br cr noBreakHyphen softHyphen");
        Add("pPr", children: "pStyle jc spacing ind keepNext keepLines pageBreakBefore widowControl contextualSpacing rPr");
        Add("rPr", children: "rStyle rFonts b i bCs iCs u strike dstrike caps smallCaps sz szCs color highlight lang rtl vanish webHidden");
        Add("tbl", children: "tblPr tblGrid tr"); Add("tblPr", children: "tblStyle tblW tblLayout tblInd jc tblBorders tblCellMar tblLook");
        Add("tblGrid", children: "gridCol"); Add("gridCol", "w");
        Add("tr", children: "trPr tc"); Add("trPr", children: "trHeight tblHeader cantSplit");
        Add("tc", children: "tcPr p tbl"); Add("tcPr", children: "tcW gridSpan vMerge vAlign tcMar tcBorders");
        Add("spacing", "before after beforeAutospacing afterAutospacing line lineRule");
        Add("ind", "left right hanging firstLine"); Add("rFonts", "ascii hAnsi"); Add("lang", "val");
        Add("tblW", "w type"); Add("tcW", "w type"); Add("tblInd", "w type"); Add("trHeight", "val hRule");
        Add("tblLayout", "type");
        Add("tblBorders", children: "top left bottom right insideH insideV");
        Add("tcBorders", children: "top left bottom right insideH insideV");
        Add("tblCellMar", children: "top left bottom right"); Add("tcMar", children: "top left bottom right");
        foreach (var edge in new[] { "top", "left", "bottom", "right", "insideH", "insideV" })
            Add(edge, "val sz space color w type");
        Add("tblLook", "val firstRow lastRow firstColumn lastColumn noHBand noVBand");
        Add("t"); Add("tab"); Add("br", "type clear"); Add("cr"); Add("noBreakHyphen"); Add("softHyphen");
        foreach (var name in new[] { "pStyle", "rStyle", "jc", "keepNext", "keepLines", "pageBreakBefore", "widowControl",
            "contextualSpacing", "b", "i", "bCs", "iCs", "u", "strike", "dstrike", "caps", "smallCaps", "sz", "szCs",
            "color", "highlight", "rtl", "vanish", "webHidden", "tblStyle", "tblHeader", "cantSplit", "gridSpan", "vMerge", "vAlign" })
            Add(name, "val");
        foreach (var element in root.DescendantsAndSelf())
        {
            if (!rules.TryGetValue(element.Name, out var rule)
                || element.Elements().Any(child => !rule.Children.Contains(child.Name))
                || element.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration
                    && !(element.Name == W + "t" && attribute.Name == XNamespace.Xml + "space")
                    && !(attribute.Name.Namespace == W && attribute.Name.LocalName.StartsWith("rsid", StringComparison.Ordinal))
                    && !rule.Attributes.Contains(attribute.Name)))
                return "OutsideOrdinaryEditableSubset";
            if (element.Name != W + "t" && element.Nodes().OfType<XText>().Any(text => !string.IsNullOrWhiteSpace(text.Value)))
                return "UnrepresentedElementText";
            if ((element.Name == W + "tblW" || element.Name == W + "tcW" || element.Name == W + "tblInd")
                && (string?)element.Attribute(W + "type") != "dxa"
                && !((string?)element.Attribute(W + "type") == "auto" && (string?)element.Attribute(W + "w") == "0"))
                return "UnrepresentedWidthUnit";
            if (element.Name == W + "br" && element.HasAttributes)
                return "NonOrdinaryBreak";
            if (element.Name == W + "u" && element.Attribute(W + "val") is { Value: not "single" })
                return "NonOrdinaryUnderline";
            if (element.Name == W + "color" && element.Attribute(W + "val") is { } color
                && (color.Value.Length != 6 || !color.Value.All(Uri.IsHexDigit)))
                return "NonOrdinaryColor";
            if (element.Name == W + "rFonts" && element.Attribute(W + "ascii") is { } ascii
                && element.Attribute(W + "hAnsi") is { } hAnsi && ascii.Value != hAnsi.Value)
                return "DistinctScriptFontFamilies";
        }
        return null;
    }
}
