using System.Globalization;
using System.Text;

namespace Free.Shared.Pdf;

/// <summary>Builds linked PDF outline dictionaries in document order.</summary>
public static class PdfOutlineObjects
{
    public static IReadOnlyList<string> Build(long root, IReadOnlyList<PdfOutlineEntry> entries,
        IReadOnlyList<long> pages, IReadOnlyList<double> heights)
    {
        var nodes = entries.Where(entry => (uint)entry.PageIndex < (uint)pages.Count
            && !string.IsNullOrWhiteSpace(entry.Title)).Select(entry => new Node(entry)).ToArray();
        if (nodes.Length == 0)
            return [];

        var ancestors = new Stack<int>();
        var children = new Dictionary<int, List<int>> { [-1] = [] };
        for (var i = 0; i < nodes.Length; i++)
        {
            while (ancestors.Count > 0 && nodes[ancestors.Peek()].Entry.Level >= nodes[i].Entry.Level)
                ancestors.Pop();
            var parent = ancestors.Count == 0 ? -1 : ancestors.Peek();
            nodes[i].Parent = parent;
            nodes[i].Position = children[parent].Count;
            children[parent].Add(i);
            children[i] = [];
            ancestors.Push(i);
        }

        var counts = new int[nodes.Length];
        for (var i = nodes.Length - 1; i >= 0; i--)
            if (nodes[i].Parent >= 0)
                counts[nodes[i].Parent] += counts[i] + 1;

        long Id(int index) => root + index + 1;
        string Children(int index)
        {
            var list = children[index];
            return list.Count == 0 ? string.Empty : FormattableString.Invariant(
                $" /First {Id(list[0])} 0 R /Last {Id(list[^1])} 0 R /Count {(index < 0 ? nodes.Length : counts[index])}");
        }

        var result = new List<string> { $"<< /Type /Outlines{Children(-1)} >>" };
        for (var i = 0; i < nodes.Length; i++)
        {
            var node = nodes[i];
            var siblings = children[node.Parent];
            var position = node.Position;
            var parentId = node.Parent < 0 ? root : Id(node.Parent);
            var previous = position > 0 ? FormattableString.Invariant($" /Prev {Id(siblings[position - 1])} 0 R") : string.Empty;
            var next = position + 1 < siblings.Count ? FormattableString.Invariant($" /Next {Id(siblings[position + 1])} 0 R") : string.Empty;
            var title = $"<FEFF{Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(node.Entry.Title.Trim()))}>";
            var x = Number(node.Entry.X);
            var y = Number(node.Entry.Y is { } top ? heights[node.Entry.PageIndex] - top : null);
            result.Add(FormattableString.Invariant($"<< /Title {title} /Parent {parentId} 0 R{previous}{next}{Children(i)} /Dest [{pages[node.Entry.PageIndex]} 0 R /XYZ {x} {y} null] >>"));
        }
        return result;
    }

    private static string Number(double? value) => value is { } number && double.IsFinite(number)
        ? number.ToString("0.###", CultureInfo.InvariantCulture) : "null";

    private sealed class Node(PdfOutlineEntry entry)
    {
        public PdfOutlineEntry Entry { get; } = entry;
        public int Parent { get; set; }
        public int Position { get; set; }
    }
}
