using FreeW.Core.Model;

namespace FreeW.App.Presentation.DocumentView;

/// <summary>A legal source prefix unit. Table rows retain canonical source intervals, including empty cells.</summary>
public sealed record DocumentNoteCellLineRange(TableCell SourceCell, Paragraph SourceParagraph,
    int DisplayStartUtf16, int DisplayLengthUtf16, bool EndsWithDiscretionaryHyphen = false);

public sealed record DocumentNoteBlockUnit(Block Source, int DisplayStartUtf16, int DisplayLengthUtf16,
    int FirstTableRow = -1, int TableRowCount = 0)
{
    /// <summary>Parallel captured cell cursors; null retains the whole-row path.</summary>
    public IReadOnlyList<DocumentNoteCellLineRange>? CellLines { get; init; }
    public int CellLineOrdinal { get; init; } = -1;
    /// <summary>Captured cantSplit policy; line continuation is permitted only after a fresh-page whole-row probe.</summary>
    public bool KeepRowTogetherWhenPossible { get; init; }
}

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

    /// <summary>Refines source units with actual renderer line boundaries, keeping the captured owner.</summary>
    public DocumentNoteBlockProjection WithMeasuredUnits(IReadOnlyList<DocumentNoteBlockUnit> units)
    {
        ArgumentNullException.ThrowIfNull(units);
        _ = Owner.Roots;
        foreach (var unit in units)
        {
            if (!Owner.Roots.Any(root => ReferenceEquals(root, unit.Source)))
                throw new InvalidOperationException("A measured note unit must retain a captured root.");
            if (unit.CellLines is null) continue;
            if (unit.Source is not Table table || unit.FirstTableRow < 0 || unit.TableRowCount != 1)
                throw new InvalidOperationException("A cell cursor must identify its captured table row.");
            if (unit.KeepRowTogetherWhenPossible != !table.Rows[unit.FirstTableRow].AllowBreakAcrossPages)
                throw new InvalidOperationException("A measured cursor must preserve its source row break policy.");
            foreach (var line in unit.CellLines)
            {
                if (!table.Rows[unit.FirstTableRow].Cells.Any(cell => ReferenceEquals(cell, line.SourceCell))
                    || !Owner.ContainerBlocks(Owner.CellContainer(line.SourceCell)).Any(block => ReferenceEquals(block, line.SourceParagraph)))
                    throw new InvalidOperationException("A cell cursor must retain its captured cell and paragraph.");
                var paragraph = TextProjection.Paragraphs.Single(p => ReferenceEquals(p.SourceParagraph, line.SourceParagraph));
                if (line.DisplayStartUtf16 < paragraph.DisplayStartUtf16 || line.DisplayLengthUtf16 < 0
                    || line.DisplayStartUtf16 + line.DisplayLengthUtf16 > paragraph.DisplayStartUtf16 + paragraph.DisplayLengthUtf16)
                    throw new InvalidOperationException("A cell cursor must retain an exact captured display interval.");
            }
        }
        return new(Owner, TextProjection, Array.AsReadOnly(units.Select(unit => unit with
        { CellLines = unit.CellLines is { } lines ? Array.AsReadOnly(lines.ToArray()) : null }).ToArray()));
    }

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
    // TextRange is a bounding transport only for parallel cell cursors. Rendering uses each
    // captured cell-line interval; its discontiguous payload must never be treated as one body slice.
    public DocumentNoteTextRange TextRange => Units.Count == 0 ? Projection.TextProjection.Slice(0, 0)
        : Projection.TextProjection.Slice(Units.Min(unit => unit.DisplayStartUtf16),
            Units.Max(unit => unit.DisplayStartUtf16 + unit.DisplayLengthUtf16) - Units.Min(unit => unit.DisplayStartUtf16));

    public string Text => Units.Any(unit => unit.CellLines is not null)
        ? string.Concat(Units.SelectMany(unit => unit.CellLines is { } lines
            ? lines.Select(line => (line.DisplayStartUtf16, line.DisplayLengthUtf16))
            : new[] { (unit.DisplayStartUtf16, unit.DisplayLengthUtf16) })
            .OrderBy(piece => piece.DisplayStartUtf16)
            .Select(piece => Projection.TextProjection.Text.Substring(piece.DisplayStartUtf16, piece.DisplayLengthUtf16)))
        : TextRange.Text;
}
