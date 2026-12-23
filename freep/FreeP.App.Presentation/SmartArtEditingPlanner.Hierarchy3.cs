using System.Globalization;
using System.Xml.Linq;
using FreeP.Core.Model;

namespace FreeP.App.Compositor;

public static partial class SmartArtEditingPlanner
{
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
        if (added.Length + removed.Length > 1 ||
            oldNodes.Keys.Intersect(newNodes.Keys).Any(id =>
                oldNodes[id].Parent != newNodes[id].Parent ||
                (oldNodes[id].Parent is null && oldNodes[id].Index != newNodes[id].Index) ||
                oldNodes[id].Node.Text != newNodes[id].Node.Text ||
                oldNodes[id].Node.IsAssistant != newNodes[id].Node.IsAssistant))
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
            if (node.Parent is null) continue;
            var incoming = connections.Elements(Dgm + "cxn").Where(e =>
                Type(e) == "parOf" && Attr(e, "srcId") == node.Parent && Attr(e, "destId") == id).ToArray();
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
