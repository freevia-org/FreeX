namespace FreeW.Core.Model;

/// <summary>Splices rich blocks into a cell paragraph without disturbing surrounding nested tables.</summary>
public sealed class PasteTableCellBlocksCommand(int blockIndex, TableParagraphAddress address, int offset,
    IReadOnlyList<Block> blocks, string? revisionAuthor = null, string? revisionDateXml = null) : IDocumentCommand
{
    private Paragraph[]? _paragraphs;
    private Table[]? _tables;
    private int[]? _offsets;
    private Paragraph? _source;
    private List<Paragraph>? _replacement;
    private List<(int Offset, Table Table)>? _insertedTables;
    public Paragraph? FirstReplacement => _replacement?.FirstOrDefault();
    public int ResultParagraphIndex { get; private set; }
    public int ResultOffset { get; private set; }
    public string Label => "Paste into table cell";

    /// <summary>Only a paste of paragraphs/tables into a cell that still resolves changes the document.</summary>
    public bool HasEffect(IDocumentCommandContext context) =>
        blocks.Count > 0 && blocks.All(b => b is Paragraph or Table)
        && RecursiveTableCellAddress.TryGetCell(context.Document, blockIndex, address, out _, out _, out _);

    public bool Prepare(TextDocument document)
    {
        if (blocks.Count == 0 || blocks.Any(b => b is not Paragraph and not Table)
            || !RecursiveTableCellAddress.TryGetCell(document, blockIndex, address, out _, out var cell, out var index))
            return false;
        var source = cell.Paragraphs[index];
        if (ReferenceEquals(_source, source) && _replacement is not null)
            return true;
        var head = DocumentModelCloner.CloneParagraph(source, RevisionClonePolicy.Preserve);
        var split = Math.Clamp(offset, 0, head.PlainText.Length);
        var tail = RevisionEditPlanner.SplitParagraph(head, split);
        tail.MarkRevision = head.MarkRevision;
        tail.MarkRevisionAuthor = head.MarkRevisionAuthor;
        tail.MarkRevisionDateXml = head.MarkRevisionDateXml;
        head.MarkRevision = RevisionKind.None;
        head.MarkRevisionAuthor = null;
        head.MarkRevisionDateXml = null;

        var paragraphs = new List<Paragraph> { head };
        var tables = new List<(int Offset, Table Table)>();
        for (var i = 0; i < blocks.Count; i++)
        {
            if (blocks[i] is Table table)
                tables.Add((index + paragraphs.Count, table));
            else if (blocks[i] is Paragraph paragraph)
            {
                var clone = DocumentModelCloner.CloneParagraph(paragraph, RevisionClonePolicy.Preserve);
                if (i == 0) Append(head, clone);
                else paragraphs.Add(clone);
            }
        }
        if (blocks[^1] is Table)
            paragraphs.Add(new Paragraph { Formatting = source.Formatting, StyleId = source.StyleId });
        ResultParagraphIndex = index + paragraphs.Count - 1;
        ResultOffset = paragraphs[^1].PlainText.Length;
        Append(paragraphs[^1], tail);
        paragraphs[^1].MarkRevision = tail.MarkRevision;
        paragraphs[^1].MarkRevisionAuthor = tail.MarkRevisionAuthor;
        paragraphs[^1].MarkRevisionDateXml = tail.MarkRevisionDateXml;
        if (revisionAuthor is not null)
            foreach (var paragraph in paragraphs.Take(paragraphs.Count - 1))
            {
                paragraph.MarkRevision = RevisionKind.Inserted;
                paragraph.MarkRevisionAuthor = revisionAuthor;
                paragraph.MarkRevisionDateXml = revisionDateXml;
            }

        _source = source;
        _replacement = paragraphs;
        _insertedTables = tables;
        return true;
    }

    public void Apply(IDocumentCommandContext context)
    {
        if (!Prepare(context.Document) || _replacement is not { } paragraphs || _insertedTables is not { } inserted
            || !RecursiveTableCellAddress.TryGetCell(context.Document, blockIndex, address, out _, out var cell, out var index))
            return;
        var tables = new List<(int Offset, Table Table)>(inserted);

        _paragraphs = [.. cell.Paragraphs];
        _tables = [.. cell.NestedTables];
        _offsets = [.. cell.NestedTableParagraphOffsets];
        cell.Paragraphs.RemoveAt(index);
        cell.Paragraphs.InsertRange(index, paragraphs);
        for (var i = 0; i < cell.NestedTables.Count; i++)
        {
            var oldOffset = i < _offsets.Length ? _offsets[i] : 0;
            tables.Add((oldOffset > index ? oldOffset + paragraphs.Count - 1 : oldOffset, cell.NestedTables[i]));
        }
        cell.NestedTables.Clear();
        cell.NestedTableParagraphOffsets.Clear();
        foreach (var item in tables.OrderBy(t => t.Offset))
        {
            cell.NestedTables.Add(item.Table);
            cell.NestedTableParagraphOffsets.Add(item.Offset);
        }
    }

    private static void Append(Paragraph target, Paragraph source)
    {
        var offset = target.PlainText.Length;
        var positions = BookmarkBoundaryMapper.Capture(target)
            .Concat(BookmarkBoundaryMapper.Capture(source).Select(p => p with { TextOffset = p.TextOffset + offset })).ToArray();
        target.Runs.AddRange(source.Runs);
        target.BookmarkNames.AddRange(source.BookmarkNames.Where(n => !target.BookmarkNames.Contains(n)));
        BookmarkBoundaryMapper.Restore(target, positions);
    }

    public void Revert(IDocumentCommandContext context)
    {
        if (_paragraphs is null || _tables is null || _offsets is null
            || !RecursiveTableCellAddress.TryGetCell(context.Document, blockIndex, address, out _, out var cell, out _))
            return;
        cell.Paragraphs.Clear();
        cell.Paragraphs.AddRange(_paragraphs);
        cell.NestedTables.Clear();
        cell.NestedTables.AddRange(_tables);
        cell.NestedTableParagraphOffsets.Clear();
        cell.NestedTableParagraphOffsets.AddRange(_offsets);
        _paragraphs = null;
        _tables = null;
        _offsets = null;
    }
}

/// <summary>Clears a recursively addressed cell, retaining its full contents for undo.</summary>
public sealed class ClearTableCellContentsCommand(int blockIndex, TableParagraphAddress address, Paragraph empty)
    : IDocumentCommand
{
    private Paragraph[]? _paragraphs;
    private Table[]? _tables;
    private int[]? _offsets;
    public string Label => "Clear table cell";

    /// <summary>Nothing changes when the addressed cell no longer resolves.</summary>
    public bool HasEffect(IDocumentCommandContext context) =>
        RecursiveTableCellAddress.TryGetCell(context.Document, blockIndex, address, out _, out _, out _);

    public void Apply(IDocumentCommandContext context)
    {
        if (!RecursiveTableCellAddress.TryGetCell(context.Document, blockIndex, address, out _, out var cell, out _))
            return;
        _paragraphs = [.. cell.Paragraphs];
        _tables = [.. cell.NestedTables];
        _offsets = [.. cell.NestedTableParagraphOffsets];
        cell.Paragraphs.Clear();
        cell.Paragraphs.Add(empty);
        cell.NestedTables.Clear();
        cell.NestedTableParagraphOffsets.Clear();
    }

    public void Revert(IDocumentCommandContext context)
    {
        if (_paragraphs is null || _tables is null || _offsets is null
            || !RecursiveTableCellAddress.TryGetCell(context.Document, blockIndex, address, out _, out var cell, out _))
            return;
        cell.Paragraphs.Clear();
        cell.Paragraphs.AddRange(_paragraphs);
        cell.NestedTables.Clear();
        cell.NestedTables.AddRange(_tables);
        cell.NestedTableParagraphOffsets.Clear();
        cell.NestedTableParagraphOffsets.AddRange(_offsets);
        _paragraphs = null;
        _tables = null;
        _offsets = null;
    }
}

/// <summary>Splits a paragraph in a recursively addressed cell as one undoable edit.</summary>
public sealed class SplitTableCellParagraphCommand(
    int blockIndex, TableParagraphAddress address, int selectionStart, int selectionEnd,
    string? revisionAuthor = null, string? revisionDateXml = null) : IDocumentCommand
{
    private Paragraph? _previous;
    private int[]? _previousTableOffsets;
    public Paragraph? SecondParagraph { get; private set; }
    public string Label => "Split table cell paragraph";

    public bool HasEffect(IDocumentCommandContext context)
    {
        if (!TryGetCell(context.Document, out var cell, out var index))
            return false;
        var paragraph = cell.Paragraphs[index];
        var length = paragraph.PlainText.Length;
        var start = Math.Clamp(Math.Min(selectionStart, selectionEnd), 0, length);
        var end = Math.Clamp(Math.Max(selectionStart, selectionEnd), start, length);
        return revisionAuthor is not null || start == end
            || RevisionEditPlanner.CanReplacePlainTextRange(paragraph, start, end - start);
    }

    public void Apply(IDocumentCommandContext context)
    {
        if (!TryGetCell(context.Document, out var cell, out var index))
            return;
        var source = cell.Paragraphs[index];
        var length = source.PlainText.Length;
        var start = Math.Clamp(Math.Min(selectionStart, selectionEnd), 0, length);
        var end = Math.Clamp(Math.Max(selectionStart, selectionEnd), start, length);
        var first = DocumentModelCloner.CloneParagraph(source, RevisionClonePolicy.Preserve);
        if (end > start)
        {
            if (revisionAuthor is not null)
                RevisionEditPlanner.DeleteRangeAsRevision(first, start, end, revisionAuthor, revisionDateXml);
            else if (!RevisionEditPlanner.TryReplacePlainTextRange(first, start, end - start, string.Empty))
                return;
        }

        var second = RevisionEditPlanner.SplitParagraph(first, start);
        second.MarkRevision = first.MarkRevision;
        second.MarkRevisionAuthor = first.MarkRevisionAuthor;
        second.MarkRevisionDateXml = first.MarkRevisionDateXml;
        first.MarkRevision = revisionAuthor is null ? RevisionKind.None : RevisionKind.Inserted;
        first.MarkRevisionAuthor = revisionAuthor;
        first.MarkRevisionDateXml = revisionDateXml;

        _previous = source;
        _previousTableOffsets = [.. cell.NestedTableParagraphOffsets];
        cell.Paragraphs[index] = first;
        cell.Paragraphs.Insert(index + 1, second);
        for (var i = 0; i < cell.NestedTableParagraphOffsets.Count; i++)
            if (cell.NestedTableParagraphOffsets[i] > index)
                cell.NestedTableParagraphOffsets[i]++;
        SecondParagraph = second;
    }

    public void Revert(IDocumentCommandContext context)
    {
        if (_previous is null || _previousTableOffsets is null || !TryGetCell(context.Document, out var cell, out var index)
            || index + 1 >= cell.Paragraphs.Count)
            return;
        cell.Paragraphs[index] = _previous;
        cell.Paragraphs.RemoveAt(index + 1);
        cell.NestedTableParagraphOffsets.Clear();
        cell.NestedTableParagraphOffsets.AddRange(_previousTableOffsets);
        _previous = null;
        SecondParagraph = null;
    }

    private bool TryGetCell(TextDocument document, out TableCell cell, out int index)
        => RecursiveTableCellAddress.TryGetCell(document, blockIndex, address, out _, out cell, out index);
}

public static class RecursiveTableCellAddress
{
    public static bool TryGetTable(TextDocument document, int blockIndex, TableParagraphAddress address, out Table table)
    {
        table = null!;
        if (blockIndex < 0 || blockIndex >= document.Blocks.Count || document.Blocks[blockIndex] is not Table root)
            return false;
        table = root;
        while (address.NestedParagraph is { } child && address.NestedTableIndex is { } nested)
        {
            if (address.RowIndex < 0 || address.RowIndex >= table.Rows.Count || address.CellIndex < 0
                || address.CellIndex >= table.Rows[address.RowIndex].Cells.Count)
                return false;
            var tables = table.Rows[address.RowIndex].Cells[address.CellIndex].NestedTables;
            if (nested < 0 || nested >= tables.Count) return false;
            table = tables[nested];
            address = child;
        }
        return address.NestedParagraph is null && address.NestedTableIndex is null;
    }

    public static bool TryGetCell(TextDocument document, int blockIndex, TableParagraphAddress address,
        out Table table, out TableCell cell, out int index)
    {
        table = null!;
        cell = null!;
        index = 0;
        if (blockIndex < 0 || blockIndex >= document.Blocks.Count || document.Blocks[blockIndex] is not Table root)
            return false;
        table = root;
        var current = address;
        while (true)
        {
            if (current.RowIndex < 0 || current.RowIndex >= table.Rows.Count || current.CellIndex < 0
                || current.CellIndex >= table.Rows[current.RowIndex].Cells.Count)
                return false;
            cell = table.Rows[current.RowIndex].Cells[current.CellIndex];
            if (current.NestedTableIndex is { } nested && current.NestedParagraph is { } child)
            {
                if (nested < 0 || nested >= cell.NestedTables.Count)
                    return false;
                table = cell.NestedTables[nested];
                current = child;
                continue;
            }
            index = current.ParagraphIndex;
            return current.NestedTableIndex is null && current.NestedParagraph is null
                && index >= 0 && index < cell.Paragraphs.Count;
        }
    }
}

/// <summary>Deletes the paragraph mark between adjacent paragraphs in a nested cell.</summary>
public sealed class MergeTableCellParagraphsCommand(
    int blockIndex, TableParagraphAddress address, string? revisionAuthor = null, string? revisionDateXml = null)
    : IDocumentCommand
{
    private Paragraph? _first;
    private Paragraph? _second;
    private int[]? _offsets;
    private bool _merged;
    public Paragraph? ResultParagraph { get; private set; }
    public string Label => "Delete table cell paragraph mark";

    public bool HasEffect(IDocumentCommandContext context)
    {
        if (!RecursiveTableCellAddress.TryGetCell(context.Document, blockIndex, address, out _, out var cell, out var index)
            || index + 1 >= cell.Paragraphs.Count || cell.NestedTableParagraphOffsets.Contains(index + 1))
            return false;
        var mark = cell.Paragraphs[index];
        return revisionAuthor is null || mark.MarkRevision == RevisionKind.None
            || (mark.MarkRevision == RevisionKind.Inserted && mark.MarkRevisionAuthor == revisionAuthor);
    }

    public void Apply(IDocumentCommandContext context)
    {
        if (!HasEffect(context)
            || !RecursiveTableCellAddress.TryGetCell(context.Document, blockIndex, address, out _, out var cell, out var index))
            return;
        _first = cell.Paragraphs[index];
        _second = cell.Paragraphs[index + 1];
        _offsets = [.. cell.NestedTableParagraphOffsets];
        var first = DocumentModelCloner.CloneParagraph(_first, RevisionClonePolicy.Preserve);
        _merged = revisionAuthor is null || first.MarkRevision == RevisionKind.Inserted;
        if (_merged)
        {
            var second = DocumentModelCloner.CloneParagraph(_second, RevisionClonePolicy.Preserve);
            var length = first.PlainText.Length;
            var boundaries = BookmarkBoundaryMapper.Capture(first)
                .Concat(BookmarkBoundaryMapper.Capture(second).Select(p => p with { TextOffset = p.TextOffset + length }))
                .ToArray();
            first.Runs.AddRange(second.Runs);
            first.BookmarkBoundaries.Clear();
            BookmarkBoundaryMapper.Restore(first, boundaries);
            first.BookmarkNames.AddRange(second.BookmarkNames.Where(name => !first.BookmarkNames.Contains(name)).ToArray());
            first.MarkRevision = second.MarkRevision;
            first.MarkRevisionAuthor = second.MarkRevisionAuthor;
            first.MarkRevisionDateXml = second.MarkRevisionDateXml;
            first.SectionBreak = second.SectionBreak;
            cell.Paragraphs.RemoveAt(index + 1);
            for (var i = 0; i < cell.NestedTableParagraphOffsets.Count; i++)
                if (cell.NestedTableParagraphOffsets[i] > index + 1)
                    cell.NestedTableParagraphOffsets[i]--;
        }
        else
        {
            first.MarkRevision = RevisionKind.Deleted;
            first.MarkRevisionAuthor = revisionAuthor;
            first.MarkRevisionDateXml = revisionDateXml;
        }
        cell.Paragraphs[index] = first;
        ResultParagraph = first;
    }

    public void Revert(IDocumentCommandContext context)
    {
        if (_first is null || _second is null || _offsets is null
            || !RecursiveTableCellAddress.TryGetCell(context.Document, blockIndex, address, out _, out var cell, out var index))
            return;
        cell.Paragraphs[index] = _first;
        if (_merged)
            cell.Paragraphs.Insert(index + 1, _second);
        cell.NestedTableParagraphOffsets.Clear();
        cell.NestedTableParagraphOffsets.AddRange(_offsets);
        _first = null;
        _second = null;
        ResultParagraph = null;
    }
}

/// <summary>Appends a row to the table containing a recursively addressed cell.</summary>
public sealed class AppendNestedTableRowCommand(int blockIndex, TableParagraphAddress address) : IDocumentCommand
{
    private Table? _table;
    private TableRow? _row;
    public string Label => "Insert Row";

    public bool HasEffect(IDocumentCommandContext context) =>
        RecursiveTableCellAddress.TryGetCell(context.Document, blockIndex, address, out _, out _, out _);

    public void Apply(IDocumentCommandContext context)
    {
        if (!RecursiveTableCellAddress.TryGetCell(context.Document, blockIndex, address, out var table, out _, out _))
            return;
        _table = table;
        _row = InsertTableRowCommand.CreateRow(table, table.Rows.Count, context);
        table.Rows.Add(_row);
    }

    public void Revert(IDocumentCommandContext context)
    {
        if (_table is not null && _row is not null)
            _table.Rows.Remove(_row);
        _table = null;
        _row = null;
    }
}

internal static class TableCellParagraphRevisionMerge
{
    public static void RemoveAt(TableCell cell, int index, bool mergeWithNext)
    {
        if (mergeWithNext)
        {
            var first = cell.Paragraphs[index];
            var next = cell.Paragraphs[index + 1];
            var length = first.PlainText.Length;
            var boundaries = BookmarkBoundaryMapper.Capture(first)
                .Concat(BookmarkBoundaryMapper.Capture(next).Select(p => p with { TextOffset = p.TextOffset + length }))
                .ToArray();
            next.Runs.InsertRange(0, first.Runs);
            next.BookmarkBoundaries.Clear();
            BookmarkBoundaryMapper.Restore(next, boundaries);
            next.BookmarkNames.InsertRange(0, first.BookmarkNames.Where(name => !next.BookmarkNames.Contains(name)).ToArray());
        }
        cell.Paragraphs.RemoveAt(index);
        for (var i = 0; i < cell.NestedTableParagraphOffsets.Count; i++)
            if (cell.NestedTableParagraphOffsets[i] > index + (mergeWithNext ? 1 : 0))
                cell.NestedTableParagraphOffsets[i]--;
    }
}

/// <summary>Rebuilds one table-cell paragraph's runs while preserving undo state.</summary>
public sealed class ReplaceCellParagraphRunsCommand(
    int blockIndex,
    int rowIndex,
    int cellStartColumn,
    int paragraphIndex,
    Action<Paragraph> rebuild) : IDocumentCommand
{
    private List<Run>? _previous;
    private List<BookmarkBoundary>? _previousBookmarks;
    private List<PermissionBoundary>? _previousPermissions;

    public string Label => "Edit table cell";

    public void Apply(IDocumentCommandContext context)
    {
        if (!TableCellCommandAddress.TryGetParagraph(
                context.Document,
                blockIndex,
                rowIndex,
                cellStartColumn,
                paragraphIndex,
                out var paragraph))
        {
            return;
        }

        _previous = [.. paragraph.Runs];
        _previousBookmarks = [.. paragraph.BookmarkBoundaries];
        _previousPermissions = [.. paragraph.PermissionBoundaries];
        rebuild(paragraph);
    }

    public void Revert(IDocumentCommandContext context)
    {
        if (_previous is null
            || !TableCellCommandAddress.TryGetParagraph(
                context.Document,
                blockIndex,
                rowIndex,
                cellStartColumn,
                paragraphIndex,
                out var paragraph))
        {
            return;
        }

        paragraph.Runs.Clear();
        paragraph.Runs.AddRange(_previous);
        paragraph.BookmarkBoundaries.Clear();
        paragraph.BookmarkBoundaries.AddRange(_previousBookmarks ?? []);
        paragraph.PermissionBoundaries.Clear();
        paragraph.PermissionBoundaries.AddRange(_previousPermissions ?? []);
        _previous = null;
    }
}

/// <summary>Replaces a range of paragraphs inside one table cell while preserving undo state.</summary>
public sealed class SpliceCellParagraphsCommand(
    int blockIndex,
    int rowIndex,
    int cellStartColumn,
    int firstParagraphIndex,
    int removeCount,
    IReadOnlyList<Paragraph> replacement) : IDocumentCommand
{
    private List<Paragraph>? _removed;

    public string Label => "Edit table cell";

    public void Apply(IDocumentCommandContext context)
    {
        if (!TableCellCommandAddress.TryGetCell(
                context.Document,
                blockIndex,
                rowIndex,
                cellStartColumn,
                out var cell))
        {
            return;
        }

        var at = Math.Clamp(firstParagraphIndex, 0, cell.Paragraphs.Count);
        var count = Math.Clamp(removeCount, 0, cell.Paragraphs.Count - at);
        _removed = cell.Paragraphs.GetRange(at, count);
        cell.Paragraphs.RemoveRange(at, count);
        cell.Paragraphs.InsertRange(at, replacement);
    }

    public void Revert(IDocumentCommandContext context)
    {
        if (_removed is null
            || !TableCellCommandAddress.TryGetCell(
                context.Document,
                blockIndex,
                rowIndex,
                cellStartColumn,
                out var cell))
        {
            return;
        }

        var at = Math.Clamp(firstParagraphIndex, 0, cell.Paragraphs.Count);
        var count = Math.Clamp(replacement.Count, 0, cell.Paragraphs.Count - at);
        cell.Paragraphs.RemoveRange(at, count);
        cell.Paragraphs.InsertRange(at, _removed);
        _removed = null;
    }
}

/// <summary>Sets a table-cell paragraph mark revision while preserving undo state.</summary>
public sealed class SetCellParagraphMarkRevisionCommand(
    int blockIndex,
    int rowIndex,
    int cellStartColumn,
    int paragraphIndex,
    RevisionKind kind,
    string? author,
    string? dateXml) : IDocumentCommand
{
    private RevisionKind _previousKind;
    private string? _previousAuthor;
    private string? _previousDateXml;
    private bool _applied;

    public string Label => kind == RevisionKind.Deleted ? "Delete Paragraph Mark" : "Insert Paragraph Mark";

    public void Apply(IDocumentCommandContext context)
    {
        if (!TableCellCommandAddress.TryGetParagraph(
                context.Document,
                blockIndex,
                rowIndex,
                cellStartColumn,
                paragraphIndex,
                out var paragraph))
        {
            return;
        }

        _previousKind = paragraph.MarkRevision;
        _previousAuthor = paragraph.MarkRevisionAuthor;
        _previousDateXml = paragraph.MarkRevisionDateXml;
        paragraph.MarkRevision = kind;
        paragraph.MarkRevisionAuthor = author;
        paragraph.MarkRevisionDateXml = dateXml;
        _applied = true;
    }

    public void Revert(IDocumentCommandContext context)
    {
        if (!_applied
            || !TableCellCommandAddress.TryGetParagraph(
                context.Document,
                blockIndex,
                rowIndex,
                cellStartColumn,
                paragraphIndex,
                out var paragraph))
        {
            return;
        }

        paragraph.MarkRevision = _previousKind;
        paragraph.MarkRevisionAuthor = _previousAuthor;
        paragraph.MarkRevisionDateXml = _previousDateXml;
        _applied = false;
    }
}

/// <summary>Changes one cell paragraph's formatting without replacing its runs.</summary>
public sealed class SetCellParagraphFormattingCommand(
    int blockIndex, int rowIndex, int cellStartColumn, int paragraphIndex,
    ParagraphFormatting formatting, bool forceTracking = false) : IDocumentCommand
{
    private readonly TableParagraphFormattingChange _change = new();
    public string Label => "Format cell paragraph";

    public bool HasEffect(IDocumentCommandContext context) =>
        TableCellCommandAddress.TryGetParagraph(context.Document, blockIndex, rowIndex, cellStartColumn,
            paragraphIndex, out var paragraph) && paragraph.Formatting != formatting;

    public void Apply(IDocumentCommandContext context)
    {
        if (!TableCellCommandAddress.TryGetParagraph(context.Document, blockIndex, rowIndex, cellStartColumn,
                paragraphIndex, out var paragraph)) return;
        _change.Apply(context, paragraph, formatting, forceTracking);
    }

    public void Revert(IDocumentCommandContext context)
    {
        if (TableCellCommandAddress.TryGetParagraph(context.Document, blockIndex, rowIndex,
                cellStartColumn, paragraphIndex, out var paragraph))
            _change.Revert(paragraph);
    }
}

/// <summary>Changes paragraph formatting at a recursive table address.</summary>
public sealed class SetTableParagraphFormattingCommand(
    int blockIndex, TableParagraphAddress address, ParagraphFormatting formatting, bool forceTracking = false) : IDocumentCommand
{
    private readonly TableParagraphFormattingChange _change = new();
    public string Label => "Format table paragraph";

    public bool HasEffect(IDocumentCommandContext context) =>
        TableCellCommandAddress.TryGetParagraph(context.Document, blockIndex, address, out var paragraph)
        && paragraph.Formatting != formatting;

    public void Apply(IDocumentCommandContext context)
    {
        if (!TableCellCommandAddress.TryGetParagraph(context.Document, blockIndex, address, out var paragraph)) return;
        _change.Apply(context, paragraph, formatting, forceTracking);
    }

    public void Revert(IDocumentCommandContext context)
    {
        if (TableCellCommandAddress.TryGetParagraph(context.Document, blockIndex, address, out var paragraph))
            _change.Revert(paragraph);
    }
}

/// <summary>Preserves the same revision and imported-list state as a body paragraph format edit.</summary>
internal sealed class TableParagraphFormattingChange
{
    private ParagraphFormatting? _previous;
    private ParagraphFormatRevision? _previousRevision;
    private PreservedNumbering? _previousNumbering;
    private bool _clearedNumbering;

    public void Apply(IDocumentCommandContext context, Paragraph paragraph, ParagraphFormatting formatting, bool forceTracking)
    {
        _previous = paragraph.Formatting;
        _previousRevision = paragraph.ParagraphFormatRevision;
        _previousNumbering = paragraph.PreservedNumbering;
        _clearedNumbering = false;
        paragraph.Formatting = formatting;
        if ((TrackedFormattingRevisionFactory.ShouldTrack(context.Document)
                || forceTracking && !context.Document.DoNotTrackFormatting)
            && formatting != _previous && paragraph.ParagraphFormatRevision is null)
            paragraph.ParagraphFormatRevision = TrackedFormattingRevisionFactory.ForParagraph(
                _previous, context.RevisionAuthor, _previousNumbering);

        if (_previousNumbering is not null && formatting.ListKind != _previous.ListKind)
        {
            paragraph.PreservedNumbering = null;
            _clearedNumbering = true;
        }
    }

    public void Revert(Paragraph paragraph)
    {
        if (_previous is null) return;
        paragraph.Formatting = _previous;
        paragraph.ParagraphFormatRevision = _previousRevision;
        if (_clearedNumbering) paragraph.PreservedNumbering = _previousNumbering;
    }
}

internal static class TableCellCommandAddress
{
    public static bool TryGetParagraph(TextDocument document, int blockIndex,
        TableParagraphAddress address, out Paragraph paragraph)
    {
        paragraph = null!;
        if (blockIndex < 0 || blockIndex >= document.Blocks.Count || document.Blocks[blockIndex] is not Table table)
            return false;

        var current = address;
        while (true)
        {
            if (current.RowIndex < 0 || current.RowIndex >= table.Rows.Count
                || current.CellIndex < 0 || current.CellIndex >= table.Rows[current.RowIndex].Cells.Count)
                return false;
            var cell = table.Rows[current.RowIndex].Cells[current.CellIndex];
            if (current.NestedTableIndex is { } nested)
            {
                if (current.NestedParagraph is null || nested < 0 || nested >= cell.NestedTables.Count)
                    return false;
                table = cell.NestedTables[nested];
                current = current.NestedParagraph;
                continue;
            }
            if (current.NestedParagraph is not null || current.ParagraphIndex < 0
                || current.ParagraphIndex >= cell.Paragraphs.Count)
                return false;
            paragraph = cell.Paragraphs[current.ParagraphIndex];
            return true;
        }
    }

    public static bool TryGetParagraph(
        TextDocument document,
        int blockIndex,
        int rowIndex,
        int cellStartColumn,
        int paragraphIndex,
        out Paragraph paragraph)
    {
        paragraph = null!;
        if (!TryGetCell(document, blockIndex, rowIndex, cellStartColumn, out var cell)
            || paragraphIndex < 0
            || paragraphIndex >= cell.Paragraphs.Count)
        {
            return false;
        }

        paragraph = cell.Paragraphs[paragraphIndex];
        return true;
    }

    public static bool TryGetCell(
        TextDocument document,
        int blockIndex,
        int rowIndex,
        int cellStartColumn,
        out TableCell cell)
    {
        cell = null!;
        if (blockIndex < 0
            || blockIndex >= document.Blocks.Count
            || document.Blocks[blockIndex] is not Table table
            || rowIndex < 0
            || rowIndex >= table.Rows.Count)
        {
            return false;
        }

        var projected = TableGridProjection.StartingAt(table.Rows[rowIndex], cellStartColumn);
        if (projected is null)
            return false;
        cell = projected.Value.Cell;
        return true;
    }
}
