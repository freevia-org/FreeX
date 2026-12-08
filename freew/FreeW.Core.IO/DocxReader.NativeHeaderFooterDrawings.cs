using System.Collections;
using System.Globalization;
using System.IO.Compression;
using System.Xml.Linq;
using Free.Shared.Opc;
using FreeW.Core.Model;
using static FreeW.Core.IO.Ooxml;

namespace FreeW.Core.IO;

public static partial class DocxReader
{
    // This wrapper exists only on the synchronous ordered-reader stack. An exact ORIGINAL run,
    // not a decoder result, name, clone or ambient flag, may bypass local group preservation.
    private sealed class NativeDrawingRelationships(IReadOnlyDictionary<string, string> targets)
        : IReadOnlyDictionary<string, string>
    {
        internal HashSet<XElement> ModeledRuns { get; } = [];
        public string this[string key] => targets[key];
        public IEnumerable<string> Keys => targets.Keys;
        public IEnumerable<string> Values => targets.Values;
        public int Count => targets.Count;
        public bool ContainsKey(string key) => targets.ContainsKey(key);
        public bool TryGetValue(string key, out string value) => targets.TryGetValue(key, out value!);
        public IEnumerator<KeyValuePair<string, string>> GetEnumerator() => targets.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private static bool IsCertifiedNativeHeaderFooterRun(XElement run, IReadOnlyDictionary<string, string> relationships)
        => relationships is NativeDrawingRelationships context && context.ModeledRuns.Contains(run);

    private static HeaderFooter? ReadNativeDrawingHeaderFooter(XElement root, string partPath,
        ZipArchive archive, TextDocument document, IReadOnlyDictionary<string, string> relationships,
        IReadOnlyDictionary<string, string> hyperlinks, IReadOnlyDictionary<int, ListKind> numbering)
    {
        var drawings = root.Descendants(W + "drawing")
            .Where(element => !element.Ancestors(W + "drawing").Any()).ToArray();
        if (drawings.Length == 0) return null; // Preserve the established no-drawing behavior.
        var context = new NativeDrawingRelationships(relationships);
        var rawRelationships = LoadPart(archive, OpcPathHelper.GetRelationshipPartName("/" + partPath.TrimStart('/')).TrimStart('/'));
        bool PreservedGroup(XElement drawing) => CanPreserveNativeChartGroup(drawing, archive, partPath, rawRelationships);
        if (!TryGetNativeHeaderFooterBlocks(root, out var blocks)
            || drawings.Any(drawing => drawing.Parent is not { } run || run.Name != W + "r"
                || run.Elements().Any(child => child != drawing && child.Name != W + "rPr")
                || run.Elements(W + "rPr").Count() > 1 || !PreservedGroup(drawing)))
            return ReadPreservedHeaderFooterSource(root, partPath, archive, document, "UnmappedNativeDrawing");

        var ordinary = new XElement(root.Name, root.Attributes(), blocks.Select(block => new XElement(block)));
        foreach (var drawing in ordinary.Descendants(W + "drawing").Where(element => !element.Ancestors(W + "drawing").Any()).ToArray()) drawing.Remove();
        if (!RemoveUnusedNativeRootIgnorable(ordinary, ordinary)
            || OrdinaryHeaderFooterSourceReason(ordinary) is not null
            || HasDuplicateNativeProperties(ordinary) || HasUnrepresentedNativeValues(ordinary)
            || ordinary.Descendants(W + "tbl").Any(table => !HasCompleteFixedHeaderFooterGrid(table)))
            return ReadPreservedHeaderFooterSource(root, partPath, archive, document, "UnmappedNativeDrawingStory");
        try { PreflightOrderedHeaderFooterContainer(root, partPath, new OrderedHeaderFooterSourcePlan(), 0, false); }
        catch (OrderedHeaderFooterUnsupportedException error)
        { return ReadPreservedHeaderFooterSource(root, partPath, archive, document, error.Reason); }
        return ReadOrderedHeaderFooter(root, partPath, archive, document, context, hyperlinks, numbering);
    }

    // Opaque chart/SmartArt groups keep their existing preserved-run representation. All XML is
    // retained; each source relationship must match the type inferred by that existing capture path.
    // Unknown/malformed relationships select whole-story preservation rather than partial capture.
    private static bool CanPreserveNativeChartGroup(XElement drawing, ZipArchive archive, string partPath, XDocument? raw)
    {
        if (!drawing.Descendants(Wpg + "wgp").Any()
            || !drawing.Descendants().Any(element => element.Name == C + "chart" || element.Name == Dgm + "relIds")) return false;
        if (!TryNativeRelationships(raw, out var relationships)) return false;
        var ids = drawing.DescendantsAndSelf().Attributes().Where(attribute => attribute.Name.Namespace == R)
            .Select(attribute => attribute.Value).Distinct(StringComparer.Ordinal).ToArray();
        if (ids.Length == 0) return false;
        var overrides = ReadContentTypeOverrides(archive); var defaults = ReadContentTypeDefaults(archive);
        foreach (var id in ids)
        {
            if (!relationships.TryGetValue(id, out var relationship) || relationship.IsExternal) return false;
            var target = OpcPathHelper.ResolveAbsolutePartName(OpcPathHelper.GetPartDirectoryName("/" + partPath.TrimStart('/')), relationship.Target);
            if (target is null || archive.GetEntry(target.TrimStart('/')) is null) return false;
            var type = overrides.GetValueOrDefault(target) ?? defaults.GetValueOrDefault(Path.GetExtension(target).TrimStart('.'));
            var expected = type switch
            {
                ChartContentType => ChartRelType, ChartExContentType => ChartExRelType,
                DiagramDataContentType => DiagramDataRelType, DiagramLayoutContentType => DiagramLayoutRelType,
                DiagramStyleContentType => DiagramStyleRelType, DiagramColorsContentType => DiagramColorsRelType,
                DiagramDrawingContentType => DiagramDrawingRelType,
                { } value when value.StartsWith("image/", StringComparison.OrdinalIgnoreCase) => ImageRelType,
                _ => null,
            };
            if (expected is null || expected != relationship.Type) return false;
        }
        return true;
    }

    private static bool TryNativeRelationships(XDocument? source, out Dictionary<string, OpcRelationship> relationships)
    {
        relationships = new(StringComparer.Ordinal);
        if (source is null) return true;
        var root = source.Root;
        if (root is null || root.Name != OpcRelationships.Namespace + "Relationships"
            || root.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration) || HasNonWhitespaceText(root)) return false;
        foreach (var element in root.Elements())
        {
            if (element.Name != OpcRelationships.Namespace + "Relationship"
                || !OpcRelationships.IsStructurallyValidRelationship(element) || element.HasElements || HasNonWhitespaceText(element)) return false;
            var relationship = OpcRelationships.Load(new XDocument(new XElement(root.Name, new XElement(element)))).Single();
            if (!relationships.TryAdd(relationship.Id, relationship)) return false;
        }
        return true;
    }
}
