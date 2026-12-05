using FreeW.Core.Model;

namespace FreeW.App.Presentation.DocumentView;

/// <summary>A legal source prefix unit. Table rows retain canonical source intervals, including empty cells.</summary>
public sealed record DocumentNoteCellLineRange(TableCell SourceCell, Paragraph SourceParagraph,
    int DisplayStartUtf16, int DisplayLengthUtf16, bool EndsWithDiscretionaryHyphen = false);

/// <summary>One captured source cell item: a paragraph interval, child-table interval or measured empty tail.</summary>
public sealed record DocumentNoteCellContentSlice(NoteContainerAddress Container, TableCell SourceCell,
    DocumentNoteCellLineRange? Line = null, Table? NestedTable = null,
    IReadOnlyList<DocumentNoteBlockUnit>? NestedUnits = null, double PaddingDip = 0, bool CompletesCell = false);

public sealed record DocumentNoteBlockUnit(Block Source, int DisplayStartUtf16, int DisplayLengthUtf16,
    int FirstTableRow = -1, int TableRowCount = 0)
{
    /// <summary>Parallel captured cell cursors; null retains the whole-row path.</summary>
    public IReadOnlyList<DocumentNoteCellLineRange>? CellLines { get; init; }
    public int CellLineOrdinal { get; init; } = -1;
    /// <summary>Captured cantSplit policy; line continuation is permitted only after a fresh-page whole-row probe.</summary>
    public bool KeepRowTogetherWhenPossible { get; init; }
    public IReadOnlyList<DocumentNoteCellContentSlice>? StructuralCells { get; init; }
    public HeaderFooterTableLayoutPlan? StructuralGrid { get; init; }
    /// <summary>Actual prepared advance from this source row-group origin; not an estimated character height.</summary>
    public double PreparedAdvanceDip { get; init; }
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
        DocumentNoteBlockUnit Freeze(DocumentNoteBlockUnit unit, Table? expectedTable = null)
        {
            if (expectedTable is null ? !Owner.Roots.Any(root => ReferenceEquals(root, unit.Source)) : !ReferenceEquals(expectedTable, unit.Source))
                throw new InvalidOperationException("A measured note unit must retain its captured table path.");
            void Line(DocumentNoteCellLineRange line, TableCell cell)
            {
                if (!ReferenceEquals(line.SourceCell, cell)
                    || !Owner.ContainerBlocks(Owner.CellContainer(cell)).Any(block => ReferenceEquals(block, line.SourceParagraph)))
                    throw new InvalidOperationException("A cell cursor must retain its captured cell and paragraph.");
                var paragraph = TextProjection.Paragraphs.Single(p => ReferenceEquals(p.SourceParagraph, line.SourceParagraph));
                if (line.DisplayStartUtf16 < paragraph.DisplayStartUtf16 || line.DisplayLengthUtf16 < 0
                    || line.DisplayStartUtf16 + line.DisplayLengthUtf16 > paragraph.DisplayStartUtf16 + paragraph.DisplayLengthUtf16)
                    throw new InvalidOperationException("A cell cursor must retain an exact captured display interval.");
            }
            if (unit.CellLines is null && unit.StructuralCells is null) return unit;
            if (unit.CellLines is not null && unit.StructuralCells is not null)
                throw new InvalidOperationException("A measured cursor must use one content transport.");
            if (unit.Source is not Table table || unit.FirstTableRow < 0 || unit.TableRowCount < 1
                || unit.FirstTableRow + unit.TableRowCount > table.Rows.Count)
                throw new InvalidOperationException("A cell cursor must identify its captured table rows.");
            var cells = table.Rows.Skip(unit.FirstTableRow).Take(unit.TableRowCount).SelectMany(row => row.Cells).ToArray();
            var cantSplit = table.Rows.Skip(unit.FirstTableRow).Take(unit.TableRowCount).Any(row => !row.AllowBreakAcrossPages);
            if (unit.KeepRowTogetherWhenPossible != cantSplit)
                throw new InvalidOperationException("A measured cursor must preserve its source row break policy.");
            if (unit.CellLines is { } lines)
                foreach (var line in lines)
                {
                    if (!cells.Any(cell => ReferenceEquals(cell, line.SourceCell))) throw new InvalidOperationException("A cursor cell is outside its captured row interval.");
                    Line(line, line.SourceCell);
                }
            if (unit.StructuralCells is not null)
            {
                if (unit.StructuralCells.Count == 0 || unit.StructuralGrid is null
                    || unit.StructuralGrid.Cells.Any(cell => cell.RowIndex < 0 || cell.RowIndex >= table.Rows.Count
                        || cell.CellIndex < 0 || cell.CellIndex >= table.Rows[cell.RowIndex].Cells.Count
                        || !ReferenceEquals(cell.SourceCell, table.Rows[cell.RowIndex].Cells[cell.CellIndex]))
                    || unit.StructuralCells.Any(slice => !unit.StructuralGrid.Cells.Any(cell => ReferenceEquals(cell.SourceCell, slice.SourceCell))))
                    throw new InvalidOperationException("A structural cursor must retain its measured source grid.");
                if (!double.IsFinite(unit.PreparedAdvanceDip) || unit.PreparedAdvanceDip < 0)
                    throw new InvalidOperationException("A structural cursor must retain a finite measured advance.");
            }
            var content = unit.StructuralCells?.Select(slice =>
            {
                if (!ReferenceEquals(slice.Container.Cell, slice.SourceCell) || !cells.Any(cell => ReferenceEquals(cell, slice.SourceCell)))
                    throw new InvalidOperationException("A structural cursor must retain its canonical cell path.");
                var blocks = Owner.ContainerBlocks(slice.Container);
                if (slice.Line is not null && slice.NestedTable is not null
                    || slice.NestedTable is null && slice.NestedUnits is not null
                    || (slice.Line is not null || slice.NestedTable is not null) && slice.PaddingDip != 0)
                    throw new InvalidOperationException("A structural cursor must identify one source content kind.");
                if (!double.IsFinite(slice.PaddingDip) || slice.PaddingDip < 0) throw new InvalidOperationException("Invalid measured cell tail.");
                if (slice.Line is { } line) Line(line, slice.SourceCell);
                if (slice.NestedTable is { } child)
                {
                    if (!blocks.Any(block => ReferenceEquals(block, child)) || slice.NestedUnits is null)
                        throw new InvalidOperationException("A child table cursor must retain its canonical container.");
                    return slice with { NestedUnits = Array.AsReadOnly(slice.NestedUnits.Select(nested => Freeze(nested, child)).ToArray()) };
                }
                return slice;
            }).ToArray();
            return unit with { CellLines = unit.CellLines is { } captured ? Array.AsReadOnly(captured.ToArray()) : null,
                StructuralCells = content is null ? null : Array.AsReadOnly(content) };
        }
        return new(Owner, TextProjection, Array.AsReadOnly(units.Select(unit => Freeze(unit)).ToArray()));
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
    public static IEnumerable<(int Start, int Length)> LeafRanges(IEnumerable<DocumentNoteBlockUnit> units)
    {
        foreach (var unit in units)
            if (unit.StructuralCells is { } content)
                foreach (var slice in content)
                {
                    if (slice.Line is { } line) yield return (line.DisplayStartUtf16, line.DisplayLengthUtf16);
                    if (slice.NestedUnits is { } nested)
                        foreach (var range in LeafRanges(nested)) yield return range;
                }
            else if (unit.CellLines is { } lines)
                foreach (var line in lines) yield return (line.DisplayStartUtf16, line.DisplayLengthUtf16);
            else yield return (unit.DisplayStartUtf16, unit.DisplayLengthUtf16);
    }
    // Bounding transport only: structural rendering always uses the captured container/ranges.
    public DocumentNoteTextRange TextRange
    {
        get
        {
            var pieces = LeafRanges(Units).ToArray();
            if (pieces.Length == 0) return Projection.TextProjection.Slice(Units.Count == 0 ? 0 : Units[0].DisplayStartUtf16, 0);
            var start = pieces.Min(piece => piece.Start); var end = pieces.Max(piece => piece.Start + piece.Length);
            return Projection.TextProjection.Slice(start, end - start);
        }
    }
    public string Text => Units.Any(unit => unit.CellLines is not null || unit.StructuralCells is not null)
        ? string.Concat(LeafRanges(Units).OrderBy(piece => piece.Start)
            .Select(piece => Projection.TextProjection.Text.Substring(piece.Start, piece.Length))) : TextRange.Text;
}
