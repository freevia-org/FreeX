using System.Globalization;
using System.Xml.Linq;
using FreeP.Core.Model;

namespace FreeP.App.Compositor;

public static partial class SmartArtEditingPlanner
{
    // The live layout owns geometry; the native cache owns authored text runs
    // and effects. Pair them by presentation identity, never by text alone.
    internal static void ApplyHierarchy3AuthoredVisuals(SmartArtShape smart, IReadOnlyList<SlideShape> shapes,
        IReadOnlyDictionary<uint, string>? cacheIds, XDocument? drawing)
    {
        if (cacheIds is null || drawing?.Root?.Element(Dsp + "spTree") is not { } tree)
            return;
        var elements = tree.Elements().Where(IsDrawingShapeElement).ToArray();
        if (elements.Length != smart.FallbackShapes.Count ||
            elements.Any(e => e.Name != Dsp + "sp" && e.Name != Dsp + "cxnSp"))
            return;
        var sources = new Dictionary<string, SlideShape>(StringComparer.Ordinal);
        for (int i = 0; i < elements.Length; i++)
            if ((string?)elements[i].Attribute("modelId") is { } id && !sources.TryAdd(id, smart.FallbackShapes[i]))
                return;
        foreach (var shape in shapes)
        {
            if (!cacheIds.TryGetValue(shape.Id, out var id) || !sources.TryGetValue(id, out var source) ||
                source.PlainText != shape.PlainText)
                continue;
            var copy = SlideCloner.CloneShape(source);
            if (copy.TextBody is not null) shape.TextBody = copy.TextBody;
            shape.Effects = copy.Effects;
        }
    }

    internal static void ApplyHierarchy3AuthoredVisuals(SmartArtShape smart, IReadOnlyList<SlideShape> shapes)
    {
        if (smart.Data is not { } data || !data.LayoutUniqueId.EndsWith("/hierarchy3", StringComparison.OrdinalIgnoreCase) ||
            smart.DrawingPartPath is not { } path || !smart.Parts.TryGetValue(path, out var drawingPart) ||
            FindDataPart(smart) is not { } dataPart)
            return;
        try
        {
            var dataXml = ParseXml(dataPart.Bytes);
            if (!IsNativeHierarchy3(data, dataXml)) return;
            ApplyHierarchy3AuthoredVisuals(smart, shapes, MapHierarchy3CacheIds(data, dataXml, shapes), ParseXml(drawingPart.Bytes));
        }
        catch (Exception ex) when (ex is FormatException or System.Xml.XmlException) { }
    }

    private static string NewDiagramId() => Guid.NewGuid().ToString("B").ToUpperInvariant();

    private static bool IsNativeHierarchy3(SmartArtData data, XDocument document) =>
        data.Family == SmartArtFamily.Hierarchy &&
        data.LayoutUniqueId.EndsWith("/hierarchy3", StringComparison.OrdinalIgnoreCase) &&
        document.Root?.Element(Dgm + "ptLst")?.Elements(Dgm + "pt")
            .Any(point => (string?)point.Attribute("type") == "pres") == true;

    private static IReadOnlyDictionary<uint, string>? MapHierarchy3CacheIds(
        SmartArtData data, XDocument document, IReadOnlyList<SlideShape> shapes)
    {
        var points = document.Root!.Element(Dgm + "ptLst")!.Elements(Dgm + "pt").ToArray();
        var edges = document.Root.Element(Dgm + "cxnLst")?.Elements(Dgm + "cxn").ToArray() ?? [];
        var visible = new List<(SmartArtNode Node, bool Root)>();
        static bool Visible(SmartArtNode node) =>
            !string.IsNullOrWhiteSpace(node.Text) || node.Children.Any(Visible);
        void Visit(SmartArtNode node, bool root)
        {
            if (!Visible(node)) return;
            visible.Add((node, root));
            foreach (var child in node.Children) Visit(child, false);
        }
        foreach (var node in data.Nodes) Visit(node, true);

        var boxes = shapes.Where(s => !s.Name.StartsWith("SmartArt_Conn_", StringComparison.Ordinal))
            .OrderBy(s => s.Id).ToArray();
        var connectors = shapes.Where(s => s.Name.StartsWith("SmartArt_Conn_", StringComparison.Ordinal))
            .OrderBy(s => s.Id).ToArray();
        if (boxes.Length != visible.Count || connectors.Length != visible.Count(n => !n.Root))
            return null;

        var result = new Dictionary<uint, string>();
        var connectorIndex = 0;
        for (var i = 0; i < visible.Count; i++)
        {
            var (node, root) = visible[i];
            if (boxes[i].PlainText != node.Text) return null;
            var textPoints = points.Where(p => (string?)p.Attribute("type") == "pres" &&
                (string?)p.Element(Dgm + "prSet")?.Attribute("presAssocID") == node.ModelId &&
                (string?)p.Element(Dgm + "prSet")?.Attribute("presName") is "rootText" or "childText").ToArray();
            if (textPoints.Length != 1) return null;
            result[boxes[i].Id] = (string)textPoints[0].Attribute("modelId")!;
            if (root) continue;

            var incoming = edges.Where(e => ((string?)e.Attribute("type") ?? "parOf") == "parOf" &&
                (string?)e.Attribute("destId") == node.ModelId).ToArray();
            if (incoming.Length != 1) return null;
            var transition = (string?)incoming[0].Attribute("parTransId");
            var lines = points.Where(p => (string?)p.Attribute("type") == "pres" &&
                (string?)p.Element(Dgm + "prSet")?.Attribute("presAssocID") == transition &&
                ((string?)p.Element(Dgm + "prSet")?.Attribute("presStyleLbl"))?.StartsWith("parChTrans", StringComparison.Ordinal) == true)
                .ToArray();
            if (lines.Length != 1) return null;
            result[connectors[connectorIndex++].Id] = (string)lines[0].Attribute("modelId")!;
        }
        return result;
    }

    // Imported hierarchy diagrams contain a second, presentation graph. Rebuilding
    // just the logical tree discards its transitions and presentation associations.
    // Limit structural edits to one leaf under an existing parent, or a sibling move.
    private static bool TryRewriteHierarchy3(
        XDocument document, SmartArtData before, SmartArtData after, out string reason)
    {
        reason = "This imported hierarchy cannot safely apply that structural edit.";
        var points = document.Root?.Element(Dgm + "ptLst");
        var connections = document.Root?.Element(Dgm + "cxnLst");
        if (points is null || connections is null)
            return false;

        static Dictionary<string, (SmartArtNode Node, string? Parent, int Index)> Index(SmartArtData data)
        {
            var result = new Dictionary<string, (SmartArtNode, string?, int)>(StringComparer.Ordinal);
            void Visit(IReadOnlyList<SmartArtNode> nodes, string? parent)
            {
                for (var i = 0; i < nodes.Count; i++)
                {
                    if (!result.TryAdd(nodes[i].ModelId, (nodes[i], parent, i)))
                        throw new InvalidOperationException();
                    Visit(nodes[i].Children, nodes[i].ModelId);
                }
            }
            Visit(data.Nodes, null);
            return result;
        }

        Dictionary<string, (SmartArtNode Node, string? Parent, int Index)> oldNodes, newNodes;
        try { oldNodes = Index(before); newNodes = Index(after); }
        catch (InvalidOperationException) { return false; }
        var added = newNodes.Keys.Except(oldNodes.Keys, StringComparer.Ordinal).ToArray();
        var removed = oldNodes.Keys.Except(newNodes.Keys, StringComparer.Ordinal).ToArray();
        var reparented = oldNodes.Keys.Intersect(newNodes.Keys)
            .Where(id => oldNodes[id].Parent != newNodes[id].Parent).ToArray();
        if (added.Length + removed.Length > 1 ||
            reparented.Length > 1 || (reparented.Length != 0 && added.Length + removed.Length != 0) ||
            oldNodes.Keys.Intersect(newNodes.Keys).Any(id =>
                (reparented.Length == 0 && oldNodes[id].Parent is null && oldNodes[id].Index != newNodes[id].Index) ||
                oldNodes[id].Node.Text != newNodes[id].Node.Text ||
                oldNodes[id].Node.IsAssistant != newNodes[id].Node.IsAssistant))
            return false;

        // A reparent may shift sibling indices, but must not also reorder
        // unrelated siblings. Compare relative order after excluding the moved leaf.
        // Independent root reordering was already unsupported before leaf reparenting;
        // it remains outside this bounded rewrite.
        if (reparented.Length == 1 && oldNodes.Keys.Where(id => id != reparented[0])
            .GroupBy(id => oldNodes[id].Parent)
            .Any(group => !group.OrderBy(id => oldNodes[id].Index)
                .SequenceEqual(group.OrderBy(id => newNodes[id].Index))))
            return false;

        static string? Attr(XElement element, string name) => (string?)element.Attribute(name);
        static string? Type(XElement element) => Attr(element, "type") ?? "parOf";
        var pointList = points.Elements(Dgm + "pt").ToArray();
        var edges = connections.Elements(Dgm + "cxn").ToArray();
        var allIds = pointList.Concat(edges).Select(e => Attr(e, "modelId")).ToArray();
        if (allIds.Any(id => !Guid.TryParse(id, out _)) ||
            allIds.Distinct(StringComparer.Ordinal).Count() != allIds.Length)
            return false;
        var pointById = pointList.ToDictionary(e => Attr(e, "modelId")!, StringComparer.Ordinal);
        if (oldNodes.Keys.Any(id => !pointById.ContainsKey(id)))
            return false;

        var changedPresentationParents = new HashSet<string>(StringComparer.Ordinal);
        void MarkPresentationParents(IEnumerable<XElement> removedEdges, IEnumerable<XElement> removedPoints)
        {
            var ids = removedPoints.Select(p => Attr(p, "modelId")).ToHashSet(StringComparer.Ordinal);
            foreach (var edge in removedEdges.Where(e => Type(e) == "presParOf"))
                if (Attr(edge, "srcId") is { } source && !ids.Contains(source))
                    changedPresentationParents.Add(source);
        }

        if (reparented.Length == 1)
        {
            var id = reparented[0];
            var oldNode = oldNodes[id];
            var newNode = newNodes[id];
            // Only a leaf crossing the root/report boundary is supported. A
            // destination must already have the corresponding native role.
            if (oldNode.Node.Children.Count != 0 || newNode.Node.Children.Count != 0 ||
                oldNode.Node.IsAssistant || oldNode.Node.Picture is not null ||
                (oldNode.Parent is null) == (newNode.Parent is null) ||
                (oldNode.Parent is { } op && oldNodes[op].Parent is not null) ||
                (newNode.Parent is { } np && (newNodes[np].Parent is not null || np == id)))
                return false;

            bool Bundle(string nodeId, bool template, out XElement[] bundlePoints, out XElement[] bundleEdges)
            {
                bundlePoints = [];
                bundleEdges = [];
                var isRoot = oldNodes[nodeId].Parent is null;
                var incoming = edges.Where(e => Type(e) == "parOf" && Attr(e, "destId") == nodeId).ToArray();
                if (incoming.Length != 1) return false;
                var parent = Attr(incoming[0], "srcId");
                if (isRoot
                    ? parent is null || !pointById.TryGetValue(parent, out var doc) || Attr(doc, "type") != "doc"
                    : parent != oldNodes[nodeId].Parent)
                    return false;
                var ids = new HashSet<string>(StringComparer.Ordinal) { nodeId };
                foreach (var name in new[] { "parTransId", "sibTransId" })
                    if (Attr(incoming[0], name) is not { } transition || !pointById.ContainsKey(transition) || !ids.Add(transition))
                        return false;
                var presentation = pointList.Where(p => Attr(p, "type") == "pres" &&
                    ids.Contains(Attr(p.Element(Dgm + "prSet") ?? new XElement("empty"), "presAssocID") ?? "")).ToArray();
                foreach (var point in presentation)
                {
                    var properties = point.Element(Dgm + "prSet")!;
                    var role = Attr(properties, "presName");
                    var style = Attr(properties, "presStyleLbl");
                    if (isRoot && role == "childShape" && template) continue;
                    if (isRoot
                        ? role is not ("root" or "rootComposite" or "rootText" or "rootConnector" or "childShape")
                        : role != "childText" && style?.StartsWith("parChTrans", StringComparison.Ordinal) != true)
                        return false;
                    ids.Add(Attr(point, "modelId")!);
                }
                if (isRoot && (!presentation.Any(p => Attr(p.Element(Dgm + "prSet")!, "presName") == "rootText") ||
                               !presentation.Any(p => Attr(p.Element(Dgm + "prSet")!, "presName") == "rootComposite")))
                    return false;
                if (!isRoot && (!presentation.Any(p => Attr(p.Element(Dgm + "prSet")!, "presName") == "childText") ||
                                !presentation.Any(p => Attr(p.Element(Dgm + "prSet")!, "presStyleLbl")?.StartsWith("parChTrans", StringComparison.Ordinal) == true)))
                    return false;
                var touching = edges.Where(e => ids.Contains(Attr(e, "srcId") ?? "") ||
                    ids.Contains(Attr(e, "destId") ?? "") || ids.Contains(Attr(e, "parTransId") ?? "") ||
                    ids.Contains(Attr(e, "sibTransId") ?? "")).ToArray();
                if (!template && touching.Any(e => ids.Contains(Attr(e, "srcId") ?? "") &&
                        !ids.Contains(Attr(e, "destId") ?? "")))
                    return false;
                bundlePoints = pointList.Where(p => ids.Contains(Attr(p, "modelId")!)).ToArray();
                bundleEdges = touching.Where(e => ids.Contains(Attr(e, "destId") ?? "")).ToArray();
                return bundleEdges.All(e => Type(e) switch
                {
                    "parOf" => e == incoming[0],
                    "presOf" => ids.Contains(Attr(e, "srcId") ?? ""),
                    "presParOf" => true,
                    _ => false
                });
            }

            var templateId = newNode.Parent is null
                ? oldNode.Parent
                : oldNodes.Where(pair => pair.Value.Parent == newNode.Parent && pair.Value.Node.Children.Count == 0)
                    .OrderBy(pair => pair.Value.Index).Select(pair => pair.Key).FirstOrDefault();
            if (templateId is null || !Bundle(id, false, out var oldPoints, out var oldEdges) ||
                !Bundle(templateId, true, out var templatePoints, out var templateEdges))
                return false;

            var remap = templatePoints.Concat(templateEdges).ToDictionary(e => Attr(e, "modelId")!,
                e => Attr(e, "modelId") == templateId ? id : NewDiagramId(), StringComparer.Ordinal);
            // Keep the moved text presentation identity so the drawing cache can
            // carry its authored text formatting and effects into the new role.
            string[] TextPresentationIds(XElement[] bundle, string owner) => bundle
                .Where(p => Attr(p, "type") == "pres" && p.Element(Dgm + "prSet") is { } properties &&
                    Attr(properties, "presAssocID") == owner && Attr(properties, "presName") is "rootText" or "childText")
                .Select(p => Attr(p, "modelId")!).ToArray();
            var oldTextIds = TextPresentationIds(oldPoints, id);
            var templateTextIds = TextPresentationIds(templatePoints, templateId);
            if (oldTextIds.Length != 1 || templateTextIds.Length != 1) return false;
            remap[templateTextIds[0]] = oldTextIds[0];
            var movedPoint = new XElement(pointById[id]);
            XElement CloneTemplate(XElement element)
            {
                var clone = new XElement(element);
                foreach (var attribute in clone.DescendantsAndSelf().Attributes())
                    if (remap.TryGetValue(attribute.Value, out var replacement))
                        attribute.Value = replacement;
                return clone;
            }
            MarkPresentationParents(oldEdges, oldPoints);
            foreach (var edge in oldEdges) edge.Remove();
            foreach (var point in oldPoints) point.Remove();
            foreach (var point in templatePoints)
                points.Add(Attr(point, "modelId") == templateId ? movedPoint : CloneTemplate(point));
            foreach (var edge in templateEdges)
            {
                var clone = CloneTemplate(edge);
                if (Type(edge) == "presParOf" && !remap.ContainsKey(Attr(edge, "srcId") ?? ""))
                {
                    var source = Attr(edge, "srcId");
                    if (source is null) return false;
                    changedPresentationParents.Add(source);
                    if (!int.TryParse(Attr(edge, "srcOrd"), NumberStyles.None, CultureInfo.InvariantCulture, out var order))
                        return false;
                    foreach (var sibling in connections.Elements(Dgm + "cxn").Where(e =>
                                 Type(e) == "presParOf" && Attr(e, "srcId") == source))
                        if (int.TryParse(Attr(sibling, "srcOrd"), out var ordinal) && ordinal > order)
                            sibling.SetAttributeValue("srcOrd", ordinal + 1);
                    clone.SetAttributeValue("srcOrd", order + 1);
                }
                connections.Add(clone);
            }
        }

        // A leaf owns its incoming transition points and the presentation points
        // explicitly associated with those three data points.
        bool TryLeaf(string id, out XElement[] ownedPoints, out XElement[] ownedEdges)
        {
            ownedPoints = [];
            ownedEdges = [];
            if (!oldNodes.TryGetValue(id, out var node) || node.Parent is null ||
                node.Node.Children.Count != 0 || node.Node.Picture is not null)
                return false;
            var incoming = edges.Where(e => Type(e) == "parOf" && Attr(e, "destId") == id &&
                Attr(e, "srcId") == node.Parent).ToArray();
            if (incoming.Length != 1)
                return false;
            var ids = new HashSet<string>(StringComparer.Ordinal) { id };
            foreach (var name in new[] { "parTransId", "sibTransId" })
            {
                var transition = Attr(incoming[0], name);
                if (transition is null || !pointById.ContainsKey(transition) || !ids.Add(transition))
                    return false;
            }
            foreach (var point in pointList.Where(p => Attr(p, "type") == "pres"))
                if (Attr(point.Element(Dgm + "prSet") ?? new XElement("empty"), "presAssocID") is { } assoc &&
                    ids.Contains(assoc))
                    ids.Add(Attr(point, "modelId")!);
            ownedPoints = pointList.Where(p => ids.Contains(Attr(p, "modelId")!)).ToArray();
            ownedEdges = edges.Where(e => ids.Contains(Attr(e, "srcId") ?? "") ||
                ids.Contains(Attr(e, "destId") ?? "") ||
                ids.Contains(Attr(e, "parTransId") ?? "") || ids.Contains(Attr(e, "sibTransId") ?? "")).ToArray();
            return ownedEdges.All(e =>
                Type(e) == "parOf" ? e == incoming[0] :
                Type(e) == "presOf" ? ids.Contains(Attr(e, "srcId") ?? "") && ids.Contains(Attr(e, "destId") ?? "") :
                Type(e) == "presParOf" && ids.Contains(Attr(e, "destId") ?? ""));
        }

        if (removed.Length == 1)
        {
            if (!TryLeaf(removed[0], out var ownedPoints, out var ownedEdges))
                return false;
            MarkPresentationParents(ownedEdges, ownedPoints);
            foreach (var edge in ownedEdges) edge.Remove();
            foreach (var point in ownedPoints) point.Remove();
        }
        else if (added.Length == 1)
        {
            var addedNode = newNodes[added[0]];
            if (addedNode.Parent is null || addedNode.Node.Children.Count != 0 || addedNode.Node.Picture is not null ||
                !Guid.TryParse(added[0], out _))
                return false;
            var template = oldNodes.Where(pair => pair.Value.Parent == addedNode.Parent &&
                    pair.Value.Node.IsAssistant == addedNode.Node.IsAssistant)
                .OrderBy(pair => Math.Abs(pair.Value.Index - addedNode.Index))
                .Select(pair => pair.Key)
                .FirstOrDefault(id => TryLeaf(id, out _, out _));
            if (template is null || !TryLeaf(template, out var ownedPoints, out var ownedEdges))
                return false;
            var remap = ownedPoints.Concat(ownedEdges).ToDictionary(
                e => Attr(e, "modelId")!, e => Attr(e, "modelId") == template ? added[0] : NewDiagramId(),
                StringComparer.Ordinal);
            XElement Clone(XElement element)
            {
                var clone = new XElement(element);
                foreach (var attribute in clone.DescendantsAndSelf().Attributes())
                    if (remap.TryGetValue(attribute.Value, out var replacement))
                        attribute.Value = replacement;
                return clone;
            }
            foreach (var point in ownedPoints)
            {
                var clone = Clone(point);
                if (Attr(point, "modelId") == template)
                    clone = BuildPointElement(addedNode.Node, added[0], clone);
                points.Add(clone);
            }
            foreach (var edge in ownedEdges)
            {
                var clone = Clone(edge);
                // Insert presentation branches beside the template, without
                // disturbing unrelated children of the same presentation point.
                if (Type(edge) == "presParOf" && !remap.ContainsKey(Attr(edge, "srcId") ?? ""))
                {
                    var source = Attr(edge, "srcId");
                    if (source is null) return false;
                    changedPresentationParents.Add(source);
                    if (!int.TryParse(Attr(edge, "srcOrd"), NumberStyles.None, CultureInfo.InvariantCulture, out var order))
                        return false;
                    foreach (var sibling in connections.Elements(Dgm + "cxn").Where(e =>
                                 Type(e) == "presParOf" && Attr(e, "srcId") == source))
                        if (int.TryParse(Attr(sibling, "srcOrd"), out var ordinal) && ordinal > order)
                            sibling.SetAttributeValue("srcOrd", ordinal + 1);
                    clone.SetAttributeValue("srcOrd", order + 1);
                }
                connections.Add(clone);
            }
        }

        // Logical order is authoritative; presentation sibling order follows it
        // only for branches with an unambiguous owner.
        foreach (var (id, node) in newNodes)
        {
            var parentId = node.Parent;
            if (parentId is null)
            {
                if (reparented.Length == 0) continue;
                var documents = points.Elements(Dgm + "pt").Where(p => Attr(p, "type") == "doc").ToArray();
                if (documents.Length != 1) return false;
                parentId = Attr(documents[0], "modelId");
            }
            var incoming = connections.Elements(Dgm + "cxn").Where(e =>
                Type(e) == "parOf" && Attr(e, "srcId") == parentId && Attr(e, "destId") == id).ToArray();
            if (incoming.Length != 1) return false;
            incoming[0].SetAttributeValue("srcOrd", node.Index);
        }
        var dataOwners = newNodes.Keys.ToDictionary(id => id, id => id, StringComparer.Ordinal);
        foreach (var edge in connections.Elements(Dgm + "cxn").Where(e => Type(e) == "parOf"))
        {
            if (Attr(edge, "destId") is not { } child || !newNodes.ContainsKey(child)) continue;
            foreach (var name in new[] { "parTransId", "sibTransId" })
                if (Attr(edge, name) is { } transition) dataOwners[transition] = child;
        }
        var owners = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var point in points.Elements(Dgm + "pt"))
            if (Attr(point, "type") == "pres" &&
                Attr(point.Element(Dgm + "prSet") ?? new XElement("empty"), "presAssocID") is { } owner &&
                dataOwners.TryGetValue(owner, out var logicalOwner))
                owners[Attr(point, "modelId")!] = logicalOwner;
        foreach (var group in connections.Elements(Dgm + "cxn").Where(e => Type(e) == "presParOf" &&
                     owners.ContainsKey(Attr(e, "destId") ?? ""))
                 .GroupBy(e => Attr(e, "srcId")))
        {
            var branches = group.ToArray();
            var parentIds = branches.Select(e => newNodes[owners[Attr(e, "destId")!]].Parent).Distinct().ToArray();
            if (parentIds.Length != 1) continue;
            var orders = branches.Select(e => int.TryParse(Attr(e, "srcOrd"), out var n) ? n : -1).Order().ToArray();
            if (orders[0] < 0 || orders.Distinct().Count() != orders.Length) continue;
            var ordered = branches.OrderBy(e => newNodes[owners[Attr(e, "destId")!]].Index)
                .ThenBy(e => int.Parse(Attr(e, "srcOrd")!, CultureInfo.InvariantCulture)).ToArray();
            for (var i = 0; i < ordered.Length; i++) ordered[i].SetAttributeValue("srcOrd", orders[i]);
        }

        // Removed branches leave holes at their former presentation parent.
        // Compact only touched parents, including non-node presentation children.
        foreach (var source in changedPresentationParents)
        {
            var siblings = connections.Elements(Dgm + "cxn")
                .Where(e => Type(e) == "presParOf" && Attr(e, "srcId") == source)
                .Select(e => (Edge: e, Ordinal: int.TryParse(Attr(e, "srcOrd"), NumberStyles.None,
                    CultureInfo.InvariantCulture, out var ordinal) ? ordinal : -1))
                .OrderBy(item => item.Ordinal).ToArray();
            if (siblings.Any(item => item.Ordinal < 0) || siblings.Select(item => item.Ordinal).Distinct().Count() != siblings.Length)
                return false;
            for (int i = 0; i < siblings.Length; i++) siblings[i].Edge.SetAttributeValue("srcOrd", i);
        }

        // Style indices are scoped to the style label, including empty template
        // nodes. A cloned presentation point must not keep its template's index.
        var logicalOrder = EnumerateNodes(after).Select((node, index) => (node.ModelId, index))
            .ToDictionary(pair => pair.ModelId, pair => pair.index, StringComparer.Ordinal);
        foreach (var group in points.Elements(Dgm + "pt")
                     .Where(p => Attr(p, "type") == "pres")
                     .Select(p => p.Element(Dgm + "prSet"))
                     .Where(p => p is not null && !string.IsNullOrEmpty(Attr(p, "presStyleLbl")))
                     .Cast<XElement>().GroupBy(p => (Role: Attr(p, "presName"), Style: Attr(p, "presStyleLbl"))))
        {
            var members = group.Select(properties =>
            {
                var association = Attr(properties, "presAssocID");
                var valid = association is not null && dataOwners.TryGetValue(association, out var owner);
                return (Properties: properties, Order: valid ? logicalOrder[dataOwners[association!]] : -1,
                    OldIndex: int.TryParse(Attr(properties, "presStyleIdx"), out var index) ? index : -1);
            }).ToArray();
            if (members.Any(member => member.Order < 0 || member.OldIndex < 0))
                return false;
            var ordered = members.OrderBy(member => member.Order).ThenBy(member => member.OldIndex).ToArray();
            for (var i = 0; i < ordered.Length; i++)
            {
                ordered[i].Properties.SetAttributeValue("presStyleIdx", i);
                ordered[i].Properties.SetAttributeValue("presStyleCnt", ordered.Length);
            }
        }
        return true;
    }
}
