using FreeW.Core.Model;

namespace FreeW.App.Presentation.DocumentView;

/// <summary>A legal source prefix unit. Table rows retain canonical source intervals, including empty cells.</summary>
public sealed record DocumentNoteBlockUnit(Block Source, int DisplayStartUtf16, int DisplayLengthUtf16,
    int FirstTableRow = -1, int TableRowCount = 0);

/// <summary>
/// Structural source intervals alongside the existing run/field projection. No model nodes or
/// synthetic placeholder characters are created. Legal table row groups share the original table width.
/// </summary>
public sealed class DocumentNoteBlockProjection
{
    private DocumentNoteBlockProjection(NoteStoryOwner owner, DocumentNoteTextProjection text,
        IReadOnlyList<DocumentNoteBlockUnit> units)
    { Owner = owner; TextProjection = text; Units = units; }

    public NoteStoryOwner Owner { get; }
    public DocumentNoteTextProjection TextProjection { get; }
    public IReadOnlyList<DocumentNoteBlockUnit> Units { get; }

    public static DocumentNoteBlockProjection? Create(TextDocument document, DocumentNoteTextProjection text)
    {
        var owner = NoteStoryOwner.Capture(document, text.NoteId, text.Kind == DocumentNoteRegionKind.Footnotes);
        var roots = owner.Roots;
        if (!owner.IsOrdered || !roots.Any(block => block is Table)) return null;
        var units = new List<DocumentNoteBlockUnit>();
        // The general body traversal groups cell paragraphs before nested tables. Note aliases
        // use authored container order; use that same owner for both structure and display bounds.
        IEnumerable<Paragraph> CanonicalParagraphs(Block source)
        {
            if (source is Paragraph paragraph) { yield return paragraph; yield break; }
            foreach (var row in ((Table)source).Rows)
                foreach (var cell in row.Cells)
                    foreach (var child in owner.ContainerBlocks(owner.CellContainer(cell)))
                        foreach (var descendant in CanonicalParagraphs(child)) yield return descendant;
        }
        foreach (var block in roots)
        {
            if (block is Table table)
            {
                var groups = DocumentViewLayoutPlanner.BuildTableRowFragmentIntervals(table);
                if (groups.Count == 0)
                {
                    var at = units.Count == 0 ? 0 : units[^1].DisplayStartUtf16 + units[^1].DisplayLengthUtf16;
                    units.Add(new(block, at, 0)); continue;
                }
                foreach (var group in groups)
                {
                    var paragraphs = table.Rows.Skip(group.FirstRow).Take(group.RowCount).SelectMany(row => row.Cells)
                        .SelectMany(cell => owner.ContainerBlocks(owner.CellContainer(cell)))
                        .SelectMany(CanonicalParagraphs).ToArray();
                    if (paragraphs.Length == 0)
                    {
                        var at = units.Count == 0 ? 0 : units[^1].DisplayStartUtf16 + units[^1].DisplayLengthUtf16;
                        units.Add(new(block, at, 0, group.FirstRow, group.RowCount)); continue;
                    }
                    var first = text.Paragraphs.Single(p => ReferenceEquals(p.SourceParagraph, paragraphs[0]));
                    var last = text.Paragraphs.Single(p => ReferenceEquals(p.SourceParagraph, paragraphs[^1]));
                    units.Add(new(block, first.DisplayStartUtf16,
                        last.DisplayStartUtf16 + last.DisplayLengthUtf16 - first.DisplayStartUtf16,
                        group.FirstRow, group.RowCount));
                }
                continue;
            }
            var paragraph = text.Paragraphs.Single(p => ReferenceEquals(p.SourceParagraph, block));
            var start = paragraph.DisplayStartUtf16;
            var end = start + paragraph.DisplayLengthUtf16;
            if (start == end) units.Add(new(block, start, 0));
            while (start < end)
            {
                var next = start;
                if (Separator(text.Text[next]))
                    next += text.Text[next] == '\r' && next + 1 < end && text.Text[next + 1] == '\n' ? 2 : 1;
                else
                {
                    while (next < end && !Separator(text.Text[next])) next++;
                    if (next < end && text.Text[next] is ' ' or '\t') next++;
                }
                units.Add(new(block, start, next - start)); start = next;
            }
        }
        // Retain the source paragraph separators at root boundaries in the text transport.
        // Geometry still comes from paragraph/block layout, never from these separator characters.
        for (var index = 0; index + 1 < units.Count; index++)
            if (!ReferenceEquals(units[index].Source, units[index + 1].Source) || units[index].FirstTableRow >= 0)
                units[index] = units[index] with
                { DisplayLengthUtf16 = units[index + 1].DisplayStartUtf16 - units[index].DisplayStartUtf16 };
        return new(owner, text, units.AsReadOnly());
    }

    public DocumentNoteBlockRange Slice(int start, int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(start); ArgumentOutOfRangeException.ThrowIfNegative(count);
        if (start > Units.Count || count > Units.Count - start) throw new ArgumentOutOfRangeException(nameof(count));
        return new(this, Units.Skip(start).Take(count).ToArray());
    }

    private static bool Separator(char value) => value is ' ' or '\t' or '\r' or '\n' or '\v' or '\f' or '\u2028' or '\u2029';
}

public sealed record DocumentNoteBlockRange(DocumentNoteBlockProjection Projection,
    IReadOnlyList<DocumentNoteBlockUnit> Units)
{
    public DocumentNoteTextRange TextRange => Units.Count == 0 ? Projection.TextProjection.Slice(0, 0)
        : Projection.TextProjection.Slice(Units[0].DisplayStartUtf16,
            Units[^1].DisplayStartUtf16 + Units[^1].DisplayLengthUtf16 - Units[0].DisplayStartUtf16);
}
