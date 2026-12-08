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
        var source = new NativeDrawingSource(archive, partPath, rawRelationships, relationships);
        bool AccountDrawing(XElement drawing)
        {
            if (CanModelNativeDrawing(drawing, source)) { context.ModeledRuns.Add(drawing.Parent!); return true; }
            return CanPreserveNativeChartGroup(drawing, archive, partPath, rawRelationships, relationships);
        }
        // A rewritten native story must not orphan even an unreferenced local relationship.
        // The modeled/preserved drawing paths account for every retained relationship below;
        // other source graph edges, including an authored empty rels part, stay whole-source.
        var referencedIds = root.DescendantsAndSelf().Attributes().Where(attribute => attribute.Name.Namespace == R)
            .Select(attribute => attribute.Value).ToHashSet(StringComparer.Ordinal);
        foreach (var drawing in drawings)
            if (NativeChartRelationshipIds(drawing, archive, partPath, source.Relationships) is { } chartIds)
                referencedIds.UnionWith(chartIds);
        if (!source.ValidRelationships || rawRelationships is not null && source.Relationships.Count == 0
            || source.Relationships.Keys.Any(id => !referencedIds.Contains(id))
            || HasNonWhitespaceText(root) || !TryGetNativeHeaderFooterBlocks(root, out var blocks)
            || drawings.Any(drawing => drawing.Parent is not { } run || run.Name != W + "r"
                || run.Elements().Any(child => child != drawing && child.Name != W + "rPr")
                || run.Elements(W + "rPr").Count() > 1 || !AccountDrawing(drawing)))
            return ReadPreservedHeaderFooterSource(root, partPath, archive, document, "UnmappedNativeDrawing");

        var ordinary = new XElement(root.Name, root.Attributes(), blocks.Select(block => new XElement(block)));
        foreach (var drawing in ordinary.Descendants(W + "drawing").Where(element => !element.Ancestors(W + "drawing").Any()).ToArray()) drawing.Remove();
        if (!RemoveUnusedNativeRootIgnorable(ordinary, ordinary)
            || OrdinaryHeaderFooterSourceReason(ordinary) is not null
            || HasDuplicateNativeProperties(ordinary) || HasUnrepresentedNativeValues(ordinary)
            || ordinary.Descendants(W + "tbl").Any(table => !HasCompleteNativeDrawingGrid(table)))
            return ReadPreservedHeaderFooterSource(root, partPath, archive, document, "UnmappedNativeDrawingStory");
        try { PreflightOrderedHeaderFooterContainer(root, partPath, new OrderedHeaderFooterSourcePlan(), 0, false); }
        catch (OrderedHeaderFooterUnsupportedException error)
        { return ReadPreservedHeaderFooterSource(root, partPath, archive, document, error.Reason); }
        var ordered = ReadOrderedHeaderFooter(root, partPath, archive, document, context, hyperlinks, numbering);
        // Preserve the established default single-table projection using the SAME decoded table/leaf
        // objects. Mixed roots stay ordered; do not create a Table alias on an ordered story.
        if (ordered.OrderedBlocks is [Table soleTable])
        {
            var legacyTableStory = new HeaderFooter { Table = soleTable };
            legacyTableStory.Paragraphs.AddRange(EnumerateTableParagraphs(soleTable));
            return legacyTableStory;
        }
        return ordered;
    }

    // Absence is an independently stored nullable cell-width intent. Only the recognition COPY
    // receives its effective grid width; original decoding retains null and writing omits tcW.
    // Explicit, auto, duplicate or unrecognized widths still cross the unchanged strict grid guard.
    private static bool HasCompleteNativeDrawingGrid(XElement table)
    {
        if (HasCompleteFixedHeaderFooterGrid(table)) return true;
        var grids = table.Elements(W + "tblGrid").ToArray();
        if (grids.Length != 1) return false;
        var columns = grids[0].Elements(W + "gridCol").ToArray();
        if (columns.Length is 0 or > 64) return false;
        foreach (var row in table.Elements(W + "tr"))
        {
            var cells = row.Elements(W + "tc").ToArray();
            if (cells.Length != columns.Length) return false;
            for (var index = 0; index < cells.Length; index++)
            {
                var properties = cells[index].Elements(W + "tcPr").ToArray();
                if (properties.Length > 1 || !PositiveDxa(columns[index], out var width)) return false;
                if (properties.SingleOrDefault()?.Elements(W + "tcW").Any() == true) continue;
                var cellProperties = properties.SingleOrDefault();
                if (cellProperties is null) { cellProperties = new XElement(W + "tcPr"); cells[index].AddFirst(cellProperties); }
                cellProperties.AddFirst(new XElement(W + "tcW", new XAttribute(W + "w", width), new XAttribute(W + "type", "dxa")));
            }
        }
        return HasCompleteFixedHeaderFooterGrid(table);
    }

    // Opaque chart/SmartArt groups keep their existing preserved-run representation. All XML is
    // retained; each source relationship must match the type inferred by that existing capture path.
    // Unknown/malformed relationships select whole-story preservation rather than partial capture.
    private static bool CanPreserveNativeChartGroup(XElement drawing, ZipArchive archive, string partPath, XDocument? raw,
        IReadOnlyDictionary<string, string> decodedTargets)
    {
        if (!drawing.Descendants(Wpg + "wgp").Any()
            || !drawing.Descendants().Any(element => element.Name == C + "chart" || element.Name == Dgm + "relIds")) return false;
        if (!TryNativeRelationships(raw, out var relationships)) return false;
        var ids = NativeChartRelationshipIds(drawing, archive, partPath, relationships);
        if (ids is null || ids.Count == 0) return false;
        var overrides = ReadContentTypeOverrides(archive); var defaults = ReadContentTypeDefaults(archive);
        foreach (var id in ids)
        {
            if (!relationships.TryGetValue(id, out var relationship) || relationship.IsExternal) return false;
            var target = OpcPathHelper.ResolveAbsolutePartName(OpcPathHelper.GetPartDirectoryName("/" + partPath.TrimStart('/')), relationship.Target);
            if (target is null || !decodedTargets.TryGetValue(id, out var decodedTarget) || target != "/" + decodedTarget.TrimStart('/')
                || archive.GetEntry(target.TrimStart('/')) is null) return false;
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

    private static HashSet<string>? NativeChartRelationshipIds(XElement drawing, ZipArchive archive, string partPath,
        IReadOnlyDictionary<string, OpcRelationship> relationships)
    {
        if (!drawing.Descendants(Wpg + "wgp").Any()
            || !drawing.Descendants().Any(element => element.Name == C + "chart" || element.Name == Dgm + "relIds")) return null;
        var attributes = drawing.DescendantsAndSelf().Attributes().Where(attribute => attribute.Name.Namespace == R).ToArray();
        if (attributes.Any(attribute => attribute.Name.LocalName is not ("id" or "embed" or "link" or "dm" or "lo" or "qs" or "cs"))) return null;
        var ids = attributes.Select(attribute => attribute.Value).ToHashSet(StringComparer.Ordinal);
        // Match the existing preservation path's additional SmartArt edge exactly. It is not an
        // arbitrary unused relationship: dataModelExt names the story's rendered diagram part.
        foreach (var id in ids.ToArray())
        {
            if (!relationships.TryGetValue(id, out var relationship) || relationship.IsExternal || relationship.Type != DiagramDataRelType) continue;
            var target = OpcPathHelper.ResolveAbsolutePartName(OpcPathHelper.GetPartDirectoryName("/" + partPath.TrimStart('/')), relationship.Target);
            if (target is null || LoadPart(archive, target.TrimStart('/')) is not { } data) return null;
            foreach (var extension in data.Descendants(Dsp + "dataModelExt"))
            {
                var renderedId = (string?)extension.Attribute("relId");
                if (renderedId is null || !relationships.TryGetValue(renderedId, out var rendered)
                    || rendered.IsExternal || rendered.Type != DiagramDrawingRelType) return null;
                ids.Add(renderedId);
            }
        }
        return ids;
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

    private sealed class NativeDrawingSource(ZipArchive archive, string partPath, XDocument? raw,
        IReadOnlyDictionary<string, string> decodedTargets)
    {
        internal ZipArchive Archive { get; } = archive;
        internal string PartPath { get; } = partPath;
        internal IReadOnlyDictionary<string, string> DecodedTargets { get; } = decodedTargets;
        internal XDocument? ContentTypes { get; } = LoadPart(archive, "[Content_Types].xml");
        internal bool ValidRelationships { get; } = TryNativeRelationships(raw, out _);
        internal IReadOnlyDictionary<string, OpcRelationship> Relationships { get; } =
            TryNativeRelationships(raw, out var relationships) ? relationships : new Dictionary<string, OpcRelationship>();
        internal IReadOnlyDictionary<string, string> Overrides { get; } = ReadContentTypeOverrides(archive);
        internal IReadOnlyDictionary<string, string> Defaults { get; } = ReadContentTypeDefaults(archive);
    }

    private static bool CanModelNativeDrawing(XElement drawing, NativeDrawingSource source)
    {
        if (!NativeNode(drawing, "", Wp + "inline", Wp + "anchor") || drawing.Elements().Count() != 1) return false;
        var container = drawing.Elements().Single(); var floating = container.Name == Wp + "anchor";
        if (!NativeContainer(container, floating, out var width, out var height)) return false;
        var graphic = container.Element(A + "graphic")!;
        if (!NativeNode(graphic, "", A + "graphicData") || graphic.Elements().Count() != 1) return false;
        var data = graphic.Element(A + "graphicData")!;
        if (!NativeNode(data, "uri", Wps + "wsp", Wpg + "wgp", Pic + "pic") || data.Elements().Count() != 1) return false;
        var payload = data.Elements().Single();
        if ((string?)data.Attribute("uri") != payload.Name.NamespaceName) return false;
        // Group has no AltText field; grouped pictures also have no retained outer docPr role.
        if (!NativeNames(container.Element(Wp + "docPr"), allowDescription: payload.Name == Wps + "wsp" || payload.Name == Pic + "pic")) return false;
        if (payload.Name == Wpg + "wgp")
            return floating && NativeGroup(payload, width, height, source, top: true);
        var transform = payload.Name == Wps + "wsp" ? payload.Element(Wps + "spPr")?.Element(A + "xfrm")
            : payload.Element(Pic + "spPr")?.Element(A + "xfrm");
        if (!NativeTransform(transform, false, out var frame) || frame.X != 0 || frame.Y != 0
            || frame.Width != width || frame.Height != height) return false;
        return payload.Name == Wps + "wsp" ? NativeShape(payload, source, grouped: false) : NativePicture(payload, source);
    }

    private static bool NativeContainer(XElement container, bool floating, out long width, out long height)
    {
        width = height = 0;
        var allowed = new[] { Wp + "simplePos", Wp + "positionH", Wp + "positionV", Wp + "extent", Wp + "effectExtent",
            Wp + "wrapNone", Wp + "wrapSquare", Wp + "wrapTight", Wp + "wrapTopAndBottom", Wp + "docPr", Wp + "cNvGraphicFramePr", A + "graphic" };
        if (!NativeNode(container, floating ? "distT distB distL distR simplePos relativeHeight behindDoc locked layoutInCell allowOverlap" : "distT distB distL distR", allowed)
            || !NativeOne(container, Wp + "extent") || !NativeOne(container, Wp + "docPr") || !NativeOne(container, A + "graphic")) return false;
        // These are actual codec invariants, not inferred defaults: distances/effect bounds,
        // locking and custom layout policies have no model storage and cannot be normalized away.
        foreach (var name in new[] { "distT", "distB", "distL", "distR" })
            if (!NativeOptionalValue(container, name, "0")) return false;
        var extent = container.Element(Wp + "extent")!;
        if (!NativeNode(extent, "cx cy") || !NativeEmu(extent, "cx", out width, positive: true)
            || !NativeEmu(extent, "cy", out height, positive: true)) return false;
        if (container.Element(Wp + "effectExtent") is { } effect
            && (!NativeNode(effect, "l t r b") || new[] { "l", "t", "r", "b" }.Any(name => !NativeRequiredValue(effect, name, "0")))) return false;
        if (container.Element(Wp + "cNvGraphicFramePr") is { } frame && !NativeEmpty(frame)) return false;
        var wraps = container.Elements().Where(element => element.Name.Namespace == Wp && element.Name.LocalName.StartsWith("wrap", StringComparison.Ordinal)).ToArray();
        if (!floating) return wraps.Length == 0 && container.Element(Wp + "simplePos") is null
            && container.Element(Wp + "positionH") is null && container.Element(Wp + "positionV") is null;
        if (!NativeOptionalBool(container, "simplePos", false) || !NativeOptionalBool(container, "locked", false)
            || !NativeOptionalBool(container, "layoutInCell", true) || !NativeOptionalBool(container, "allowOverlap", true)
            || !NativeBool(container.Attribute("behindDoc"), out var behind)
            || !int.TryParse((string?)container.Attribute("relativeHeight"), NumberStyles.None, CultureInfo.InvariantCulture, out var order) || order < 0
            || !NativeOne(container, Wp + "simplePos") || wraps.Length != 1) return false;
        var simple = container.Element(Wp + "simplePos")!;
        if (!NativeNode(simple, "x y") || !NativeRequiredValue(simple, "x", "0") || !NativeRequiredValue(simple, "y", "0")) return false;
        foreach (var horizontal in new[] { true, false })
        {
            var position = container.Element(Wp + (horizontal ? "positionH" : "positionV"));
            if (position is null || !NativeNode(position, "relativeFrom", Wp + "posOffset") || !NativeOne(position, Wp + "posOffset")) return false;
            var relative = (string?)position.Attribute("relativeFrom");
            if (horizontal ? relative is not ("margin" or "page" or "column") : relative is not ("margin" or "page" or "paragraph")) return false;
            var offset = position.Element(Wp + "posOffset")!;
            if (offset.HasAttributes || offset.HasElements || !NativeEmuValue(offset.Value, out _)) return false;
        }
        var wrap = wraps[0];
        if (wrap.Name == Wp + "wrapNone") return NativeEmpty(wrap);
        if (behind) return false; // Reader folds behindDoc into Behind, losing any other wrap.
        if (wrap.Name == Wp + "wrapTopAndBottom") return NativeEmpty(wrap);
        if (!NativeNode(wrap, "wrapText", Wp + "wrapPolygon")
            || (string?)wrap.Attribute("wrapText") is not ("bothSides" or "left" or "right" or "largest")) return false;
        if (wrap.Name == Wp + "wrapSquare") return !wrap.HasElements;
        if (wrap.Name != Wp + "wrapTight" || !NativeOne(wrap, Wp + "wrapPolygon")) return false;
        var polygon = wrap.Element(Wp + "wrapPolygon")!;
        if (!NativeNodeCore(polygon, "edited", [Wp + "start", Wp + "lineTo"], repeated: Wp + "lineTo")
            || !NativeRequiredValue(polygon, "edited", "0")) return false;
        var points = polygon.Elements().ToArray();
        var expected = new[] { (0L, 0L), (0L, 21600L), (21600L, 21600L), (21600L, 0L), (0L, 0L) };
        return points.Length == expected.Length && points.Select((point, index) => NativeNode(point, "x y")
            && NativeInteger(point, "x", out var x) && NativeInteger(point, "y", out var y)
            && (x, y) == expected[index] && point.Name == Wp + (index == 0 ? "start" : "lineTo")).All(value => value);
    }

    private readonly record struct NativeFrame(long X, long Y, long Width, long Height, long ChildX, long ChildY, long ChildWidth, long ChildHeight, int Rotation);
    private static bool NativeTransform(XElement? element, bool group, out NativeFrame frame)
    {
        frame = default;
        if (element is null || !NativeNode(element, "rot flipH flipV", A + "off", A + "ext", A + "chOff", A + "chExt")
            || !NativeOne(element, A + "off") || !NativeOne(element, A + "ext")) return false;
        if (!group && (element.Element(A + "chOff") is not null || element.Element(A + "chExt") is not null)) return false;
        if (element.Attribute("rot") is { } rotation && !int.TryParse(rotation.Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _)) return false;
        foreach (var name in new[] { "flipH", "flipV" }) if (element.Attribute(name) is { } value && !NativeBool(value, out _)) return false;
        var off = element.Element(A + "off")!; var ext = element.Element(A + "ext")!;
        if (!NativeNode(off, "x y") || !NativeEmu(off, "x", out var x) || !NativeEmu(off, "y", out var y)
            || !NativeNode(ext, "cx cy") || !NativeEmu(ext, "cx", out var width, true) || !NativeEmu(ext, "cy", out var height, true)) return false;
        long childX = 0, childY = 0, childWidth = 0, childHeight = 0;
        if (group)
        {
            var childOff = element.Element(A + "chOff"); var childExt = element.Element(A + "chExt");
            if (childOff is null || childExt is null || !NativeNode(childOff, "x y") || !NativeNode(childExt, "cx cy")
                || !NativeEmu(childOff, "x", out childX) || !NativeEmu(childOff, "y", out childY)
                || !NativeEmu(childExt, "cx", out childWidth, true) || !NativeEmu(childExt, "cy", out childHeight, true)) return false;
        }
        var angle = element.Attribute("rot") is { } token ? int.Parse(token.Value, CultureInfo.InvariantCulture) : 0;
        frame = new(x, y, width, height, childX, childY, childWidth, childHeight, angle); return true;
    }

    private static bool NativeGroup(XElement group, long width, long height, NativeDrawingSource source, bool top)
    {
        if (group.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration) || HasNonWhitespaceText(group)) return false;
        var children = group.Elements().ToArray();
        if (children.Length < 4 || children[0].Name != Wpg + "cNvPr" || children[1].Name != Wpg + "cNvGrpSpPr"
            || children[2].Name != Wpg + "grpSpPr" || !NativeNames(children[0], false) || !NativeEmpty(children[1])
            || !NativeNode(children[2], "", A + "xfrm") || !NativeOne(children[2], A + "xfrm")
            || !NativeTransform(children[2].Element(A + "xfrm"), true, out var frame)
            || top && (frame.X != 0 || frame.Y != 0 || frame.Width != width || frame.Height != height)) return false;
        // Exactly reproduce the existing decoder's affine normalization, including nonzero origins,
        // out-of-box/negative offsets and nested groups. Unrepresentable EMU rounding/skew is preserved.
        var scaleX = NativeEmuToPoints(width) / NativeEmuToPoints(frame.ChildWidth);
        var scaleY = NativeEmuToPoints(height) / NativeEmuToPoints(frame.ChildHeight);
        foreach (var child in children.Skip(3))
        {
            // The old nested-wgp encoding is the same fully checked group grammar.
            // Its existing compatibility decoder normalizes it to grpSp on save.
            var nested = child.Name == Wpg + "grpSp" || child.Name == Wpg + "wgp";
            var transform = nested ? child.Element(Wpg + "grpSpPr")?.Element(A + "xfrm")
                : child.Name == Wps + "wsp" ? child.Element(Wps + "spPr")?.Element(A + "xfrm")
                : child.Name == Pic + "pic" ? child.Element(Pic + "spPr")?.Element(A + "xfrm") : null;
            if (!NativeTransform(transform, nested, out var childFrame)) return false;
            if (scaleX != scaleY && childFrame.Rotation % 10800000 != 0) return false; // Nonuniform scale/rotation does not commute.
            var x = (NativeEmuToPoints(childFrame.X) - NativeEmuToPoints(frame.ChildX)) * scaleX;
            var y = (NativeEmuToPoints(childFrame.Y) - NativeEmuToPoints(frame.ChildY)) * scaleY;
            var w = NativeEmuToPoints(childFrame.Width) * scaleX; var h = NativeEmuToPoints(childFrame.Height) * scaleY;
            if (!NativePointRoundTrip(x) || !NativePointRoundTrip(y) || !NativePointRoundTrip(w) || !NativePointRoundTrip(h)) return false;
            if (nested ? !NativeGroup(child, PointsToEmu(w), PointsToEmu(h), source, top: false)
                : child.Name == Wps + "wsp" ? !NativeShape(child, source, grouped: true)
                : child.Name == Pic + "pic" ? !NativePicture(child, source) : true) return false;
        }
        return true;
    }

    private static bool NativeShape(XElement shape, NativeDrawingSource source, bool grouped)
    {
        if (!NativeNode(shape, "", Wps + "cNvPr", Wps + "cNvSpPr", Wps + "cNvCnPr", Wps + "spPr", Wps + "txbx", Wps + "bodyPr")
            || !NativeOne(shape, Wps + "spPr") || !NativeOne(shape, Wps + "bodyPr")
            || shape.Elements(Wps + "cNvSpPr").Count() + shape.Elements(Wps + "cNvCnPr").Count() != 1) return false;
        if (shape.Element(Wps + "cNvPr") is { } names && !NativeNames(names, allowDescription: grouped)) return false;
        var nonvisual = shape.Element(Wps + "cNvSpPr") ?? shape.Element(Wps + "cNvCnPr");
        if (!NativeEmpty(nonvisual!)) return false;
        var properties = shape.Element(Wps + "spPr")!;
        if (!NativeShapeProperties(properties, picture: false)) return false;
        var body = shape.Element(Wps + "bodyPr")!;
        if (!NativeNode(body, "lIns tIns rIns bIns anchor anchorCtr vert rot")) return false;
        foreach (var name in new[] { "lIns", "tIns", "rIns", "bIns" })
            if (body.Attribute(name) is { } inset && !int.TryParse(inset.Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _)) return false;
        if (body.Attribute("anchor") is { Value: not ("t" or "ctr" or "b" or "just" or "dist") }) return false;
        if (body.Attribute("anchorCtr") is { } centered && !NativeBool(centered, out _)) return false;
        // Only the two mapped vertical-direction forms have a typed/native writer representation.
        var vertical = (string?)body.Attribute("vert"); var rotation = (string?)body.Attribute("rot");
        if (vertical is not null || rotation is not null)
            if (vertical != "eaVert" || rotation is not ("5400000" or "-5400000")) return false;
        var textbox = shape.Element(Wps + "txbx");
        if (textbox is null)
        {
            // Legacy marker names can select another decoder when there is no real WPS text body.
            var name = (string?)shape.Element(Wps + "cNvPr")?.Attribute("name");
            if (vertical is not null || rotation is not null) return false;
            return !grouped || name is null || !name.StartsWith("GroupChild:", StringComparison.Ordinal)
                || name.StartsWith("GroupChild:Shape:", StringComparison.Ordinal);
        }
        if (!NativeNode(textbox, "", W + "txbxContent") || !NativeOne(textbox, W + "txbxContent")) return false;
        var content = textbox.Element(W + "txbxContent")!;
        if (!NativeNodeCore(content, "", [W + "p"], repeated: W + "p") || !content.HasElements) return false;
        var ordinary = new XElement(W + "hdr", content.Elements().Select(element => new XElement(element)));
        return OrdinaryHeaderFooterSourceReason(ordinary) is null && !HasDuplicateNativeProperties(ordinary) && !HasUnrepresentedNativeValues(ordinary);
    }

    private static bool NativeShapeProperties(XElement properties, bool picture)
    {
        if (!NativeNode(properties, "", A + "xfrm", A + "prstGeom", A + "custGeom", A + "solidFill", A + "noFill", A + "ln")
            || !NativeOne(properties, A + "xfrm")
            || properties.Elements(A + "prstGeom").Count() + properties.Elements(A + "custGeom").Count() != 1
            || properties.Elements(A + "solidFill").Count() + properties.Elements(A + "noFill").Count() > 1) return false;
        if (properties.Element(A + "prstGeom") is { } preset)
        {
            var token = (string?)preset.Attribute("prst");
            if (!NativeNode(preset, "prst", A + "avLst") || !NativeOne(preset, A + "avLst")
                || !PresetShapeGeometry.IsSupported(token) || picture && token != "rect") return false;
            var adjustments = preset.Element(A + "avLst")!;
            if (!NativeNodeCore(adjustments, "", [A + "gd"], repeated: A + "gd")) return false;
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var adjustment in adjustments.Elements())
            {
                var name = (string?)adjustment.Attribute("name"); var formula = (string?)adjustment.Attribute("fmla");
                if (!NativeNode(adjustment, "name fmla") || string.IsNullOrEmpty(name) || !names.Add(name) || string.IsNullOrWhiteSpace(formula)) return false;
                if (picture) return false;
                // The preset geometry engine supports literal adjustment values; unknown formulas
                // are retained as source, not claimed equivalent to the rendered preset.
                if (!formula.StartsWith("val ", StringComparison.Ordinal) || !NativeLong(formula[4..], out _)) return false;
            }
        }
        if (properties.Element(A + "custGeom") is { } geometry && (picture || !NativeCustomGeometry(geometry))) return false;
        if (picture && (properties.Element(A + "solidFill") is not null || properties.Element(A + "noFill") is not null)) return false;
        if (properties.Element(A + "solidFill") is { } fill && !NativeColorFill(fill)) return false;
        if (properties.Element(A + "noFill") is { } noFill && (picture || !NativeEmpty(noFill))) return false;
        if (properties.Element(A + "ln") is { } line && !NativeLine(line, picture)) return false;
        return true;
    }

    private static bool NativeCustomGeometry(XElement geometry)
    {
        if (!NativeNode(geometry, "", A + "avLst", A + "gdLst", A + "ahLst", A + "cxnLst", A + "rect", A + "pathLst")) return false;
        foreach (var name in new[] { "avLst", "gdLst", "ahLst", "cxnLst" })
            if (geometry.Element(A + name) is { } element && !NativeEmpty(element)) return false;
        var paths = geometry.Element(A + "pathLst");
        if (paths is null || !NativeNode(paths, "", A + "path") || !NativeOne(paths, A + "path")) return false;
        var path = paths.Element(A + "path")!;
        if (!NativeNodeCore(path, "w h", [A + "moveTo", A + "lnTo", A + "cubicBezTo", A + "close"], allowRepeated: true)
            || !NativeInteger(path, "w", out var width) || !NativeInteger(path, "h", out var height) || width <= 0 || height <= 0) return false;
        if (geometry.Element(A + "rect") is { } rect && (!NativeNode(rect, "l t r b")
            || !NativeRequiredValue(rect, "l", "0") || !NativeRequiredValue(rect, "t", "0")
            || (string?)rect.Attribute("r") is not { } right || right != "r" && right != width.ToString(CultureInfo.InvariantCulture)
            || (string?)rect.Attribute("b") is not { } bottom || bottom != "b" && bottom != height.ToString(CultureInfo.InvariantCulture))) return false;
        var open = false;
        foreach (var segment in path.Elements())
        {
            var count = segment.Name == A + "close" ? 0 : segment.Name == A + "cubicBezTo" ? 3 : 1;
            if (!NativeNodeCore(segment, "", [A + "pt"], repeated: A + "pt") || segment.Elements().Count() != count) return false;
            if (segment.Name == A + "moveTo") open = true;
            else if (!open) return false;
            if (segment.Name == A + "close") open = false;
            foreach (var point in segment.Elements())
                if (!NativeNode(point, "x y") || !NativeInteger(point, "x", out _) || !NativeInteger(point, "y", out _)) return false;
        }
        return path.HasElements;
    }

    private static bool NativePicture(XElement picture, NativeDrawingSource source)
    {
        if (!source.ValidRelationships || !NativeNode(picture, "", Pic + "nvPicPr", Pic + "blipFill", Pic + "spPr")
            || !NativeOne(picture, Pic + "nvPicPr") || !NativeOne(picture, Pic + "blipFill") || !NativeOne(picture, Pic + "spPr")) return false;
        var nonvisual = picture.Element(Pic + "nvPicPr")!;
        if (!NativeNode(nonvisual, "", Pic + "cNvPr", Pic + "cNvPicPr") || !NativeOne(nonvisual, Pic + "cNvPr")
            || !NativeOne(nonvisual, Pic + "cNvPicPr") || !NativeNames(nonvisual.Element(Pic + "cNvPr"), false)) return false;
        // Picture edit locks have no typed storage; even a known-looking noChangeAspect
        // bit must remain source data rather than disappearing from a modeled child.
        if (!NativeEmpty(nonvisual.Element(Pic + "cNvPicPr")!)) return false;
        var fill = picture.Element(Pic + "blipFill")!;
        if (!NativeNode(fill, "", A + "blip", A + "srcRect", A + "stretch")
            || !NativeOne(fill, A + "blip") || !NativeOne(fill, A + "stretch")) return false;
        var blip = fill.Element(A + "blip")!;
        if (blip.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration && attribute.Name != R + "embed")
            || blip.HasElements || HasNonWhitespaceText(blip) || string.IsNullOrEmpty((string?)blip.Attribute(R + "embed"))) return false;
        var id = (string)blip.Attribute(R + "embed")!;
        if (!source.Relationships.TryGetValue(id, out var relationship) || relationship.IsExternal || relationship.Type != ImageRelType) return false;
        var target = OpcPathHelper.ResolveAbsolutePartName(OpcPathHelper.GetPartDirectoryName("/" + source.PartPath.TrimStart('/')), relationship.Target);
        if (target is null || !source.DecodedTargets.TryGetValue(id, out var decodedTarget)
            || target != "/" + decodedTarget.TrimStart('/') || source.Archive.GetEntry(target.TrimStart('/')) is not { } entry
            || source.Archive.Entries.Count(value => string.Equals("/" + value.FullName.TrimStart('/'), target, StringComparison.OrdinalIgnoreCase)) != 1) return false;
        using var stream = entry.Open(); using var copy = new MemoryStream(); stream.CopyTo(copy); var bytes = copy.ToArray();
        if (!InlineImage.HasRecognisedSignature(bytes)) return false;
        var format = InlineImage.DetectFormat(bytes); var extension = Path.GetExtension(target).TrimStart('.');
        if (InlineImage.FormatForExtension(extension) != format) return false;
        var contentType = source.Overrides.GetValueOrDefault(target) ?? source.Defaults.GetValueOrDefault(extension);
        var expected = format switch { ImageFormat.Png => "image/png", ImageFormat.Jpeg => "image/jpeg", ImageFormat.Gif => "image/gif",
            ImageFormat.Bmp => "image/bmp", ImageFormat.Tiff => "image/tiff", ImageFormat.Emf => "image/x-emf", ImageFormat.Wmf => "image/x-wmf", _ => null };
        if (contentType != expected || !NativeImageContentType(source.ContentTypes, target, extension, expected)) return false;
        if (fill.Element(A + "srcRect") is { } crop)
        {
            if (!NativeNode(crop, "l r t b")) return false;
            foreach (var name in new[] { "l", "r", "t", "b" })
                if (crop.Attribute(name) is { } value && (!int.TryParse(value.Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var percent)
                    || Math.Round((percent / 100000.0) * 100000) != percent)) return false;
        }
        var stretch = fill.Element(A + "stretch")!;
        if (!NativeNode(stretch, "", A + "fillRect") || !NativeOne(stretch, A + "fillRect") || !NativeEmpty(stretch.Element(A + "fillRect")!)) return false;
        return NativeShapeProperties(picture.Element(Pic + "spPr")!, picture: true);
    }

    private static bool NativeImageContentType(XDocument? source, string target, string extension, string? expected)
    {
        XNamespace types = "http://schemas.openxmlformats.org/package/2006/content-types";
        var root = source?.Root;
        if (root is null || root.Name != types + "Types" || expected is null) return false;
        var overrides = root.Elements(types + "Override").Where(element => string.Equals((string?)element.Attribute("PartName"), target, StringComparison.OrdinalIgnoreCase)).ToArray();
        var defaults = root.Elements(types + "Default").Where(element => string.Equals((string?)element.Attribute("Extension"), extension, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (overrides.Length > 1 || defaults.Length > 1) return false;
        var declaration = overrides.SingleOrDefault() ?? defaults.SingleOrDefault();
        return declaration is not null && NativeNode(declaration, declaration.Name == types + "Override" ? "PartName ContentType" : "Extension ContentType")
            && (string?)declaration.Attribute("ContentType") == expected;
    }

    private static bool NativeColorFill(XElement fill)
    {
        if (!NativeNode(fill, "", A + "srgbClr") || !NativeOne(fill, A + "srgbClr")) return false;
        var color = fill.Element(A + "srgbClr")!; var value = (string?)color.Attribute("val");
        return NativeNode(color, "val") && value is { Length: 6 } && value.All(Uri.IsHexDigit);
    }

    private static bool NativeLine(XElement line, bool picture)
    {
        if (!NativeNode(line, "w cmpd", A + "solidFill", A + "prstDash", A + "headEnd", A + "tailEnd")) return false;
        if (line.Attribute("w") is { } width && (!int.TryParse(width.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var emu)
            || emu <= 0 || !NativePointRoundTrip(NativeEmuToPoints(emu)) || picture && emu < 9525)) return false;
        if (line.Attribute("cmpd") is { Value: not ("sng" or "dbl" or "thickThin" or "thinThick" or "tri") } || picture && line.Attribute("cmpd") is not null) return false;
        var fill = line.Element(A + "solidFill");
        if (fill is not null && !NativeColorFill(fill)) return false;
        if (fill is null && (line.HasAttributes || line.Element(A + "prstDash") is not null)) return false;
        if (line.Element(A + "prstDash") is { } dash && (!NativeNode(dash, "val") || (string?)dash.Attribute("val") is not
            ("solid" or "dot" or "dash" or "lgDash" or "dashDot" or "lgDashDot" or "lgDashDotDot" or "sysDash" or "sysDot" or "sysDashDot" or "sysDashDotDot"))) return false;
        foreach (var name in new[] { "headEnd", "tailEnd" })
        {
            if (line.Element(A + name) is not { } end) continue;
            if (picture || !NativeNode(end, "type w len") || (string?)end.Attribute("type") is not ("none" or "triangle" or "stealth" or "diamond" or "oval" or "arrow")
                || end.Attribute("w") is { Value: not ("sm" or "med" or "lg") } || end.Attribute("len") is { Value: not ("sm" or "med" or "lg") }) return false;
        }
        return true;
    }

    private static bool NativeNames(XElement? element, bool allowDescription)
        => element is not null && NativeNode(element, allowDescription ? "id name descr" : "id name")
            && element.Attribute("name") is not null
            && uint.TryParse((string?)element.Attribute("id"), NumberStyles.None, CultureInfo.InvariantCulture, out _)
            && (element.Attribute("descr") is not { Value.Length: 0 });

    private static bool NativeNode(XElement element, string attributes, params XName[] children)
        => NativeNodeCore(element, attributes, children, repeated: null, allowRepeated: false);
    private static bool NativeNodeCore(XElement element, string attributes, XName[] children, XName? repeated = null, bool allowRepeated = false)
    {
        var allowedAttributes = attributes.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(name => (XName)name).ToHashSet();
        if (element.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration && !allowedAttributes.Contains(attribute.Name)) || HasNonWhitespaceText(element)) return false;
        var allowed = children.ToHashSet();
        if (element.Elements().Any(child => !allowed.Contains(child.Name))) return false;
        if (allowRepeated) return true; // Path segment order is a meaningful repeated choice.
        if (element.Elements().Where(child => child.Name != repeated).GroupBy(child => child.Name).Any(group => group.Count() > 1)) return false;
        var previous = -1;
        foreach (var child in element.Elements())
        {
            var position = Array.IndexOf(children, child.Name);
            if (position < previous) return false;
            previous = position;
        }
        return true;
    }
    private static bool NativeEmpty(XElement element) => NativeNode(element, "");
    private static bool NativeOne(XElement element, XName child) => element.Elements(child).Count() == 1;
    private static bool NativeRequiredValue(XElement element, string name, string value) => (string?)element.Attribute(name) == value;
    private static bool NativeOptionalValue(XElement element, string name, string value) => element.Attribute(name) is not { } attribute || attribute.Value == value;
    private static bool NativeOptionalBool(XElement element, string name, bool expected) => element.Attribute(name) is not { } attribute || NativeBool(attribute, out var value) && value == expected;
    private static bool NativeBool(XAttribute? attribute, out bool value)
    {
        value = attribute?.Value is "1" or "true";
        return attribute?.Value is "0" or "1" or "false" or "true";
    }
    private static bool NativeLong(string? value, out long result) => long.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out result);
    private static bool NativeInteger(XElement element, string name, out long result) => NativeLong((string?)element.Attribute(name), out result);
    private static bool NativeEmu(XElement element, string name, out long result, bool positive = false)
        => NativeEmuValue((string?)element.Attribute(name), out result) && (!positive || result > 0);
    private static bool NativeEmuValue(string? value, out long result)
        => NativeLong(value, out result) && NativePointRoundTrip(NativeEmuToPoints(result)) && PointsToEmu(NativeEmuToPoints(result)) == result;
    private static double NativeEmuToPoints(long value) => value / 12700d;
    private static bool NativePointRoundTrip(double value)
        => double.IsFinite(value) && value * 12700 > long.MinValue && value * 12700 < long.MaxValue && NativeEmuToPoints(PointsToEmu(value)) == value;

}
