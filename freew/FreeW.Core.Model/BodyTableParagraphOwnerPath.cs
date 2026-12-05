namespace FreeW.Core.Model;

// Body-only nested ownership. Every step retains the authored parent membership and offsets;
// equal-data replacement and address reuse cannot acquire the captured paragraph's authority.
internal sealed class BodyTableParagraphOwnerPath
{
    private sealed record Step(Table Table, HeaderFooterWrapperOwnership Wrapper, int RowIndex, TableRow Row,
        int Column, TableCell Cell, TableContentControl? RowControl, TableContentControl? CellControl,
        Paragraph[] Paragraphs, Table[] NestedTables, int[] Offsets, int NestedIndex, Table Child);
    private readonly TextDocument _document;
    private readonly Table _root;
    private readonly Step[] _steps;
    private BodyTableParagraphOwnerPath(TextDocument document, Table root, Step[] steps)
    { _document = document; _root = root; _steps = steps; }
    internal Table Root => _root;
    internal static BodyTableParagraphOwnerPath Capture(TextDocument document, int tableIndex,
        IReadOnlyList<(int RowIndex, int CellStartColumn, int NestedTableIndex)> ancestors)
    {
        if (ancestors.Count > 64 || tableIndex < 0 || tableIndex >= document.Blocks.Count
            || document.Blocks[tableIndex] is not Table root) throw Stale();
        var table = root; var steps = new List<Step>();
        var seen = new HashSet<Table>(ReferenceEqualityComparer.Instance) { root };
        foreach (var address in ancestors)
        {
            var cell = CellAt(table, address.RowIndex, address.CellStartColumn) ?? throw Stale();
            if (address.NestedTableIndex < 0 || address.NestedTableIndex >= cell.NestedTables.Count) throw Stale();
            ValidateOrderedCell(cell);
            var child = cell.NestedTables[address.NestedTableIndex];
            if (!seen.Add(child)) throw Stale();
            var row = table.Rows[address.RowIndex];
            steps.Add(new(table, new(table), address.RowIndex, row, address.CellStartColumn, cell,
                row.RowContentControl, cell.CellContentControl, cell.Paragraphs.ToArray(),
                cell.NestedTables.ToArray(), cell.NestedTableParagraphOffsets.ToArray(), address.NestedTableIndex, child));
            table = child;
        }
        return new(document, root, steps.ToArray());
    }
    internal Table Resolve(TextDocument document, int tableIndex)
    {
        if (!ReferenceEquals(document, _document) || tableIndex < 0 || tableIndex >= document.Blocks.Count
            || !ReferenceEquals(document.Blocks[tableIndex], _root)) throw Stale();
        var table = _root;
        foreach (var step in _steps)
        {
            if (!ReferenceEquals(table, step.Table) || !step.Wrapper.SameOwner(new(table))
                || step.RowIndex >= table.Rows.Count || !ReferenceEquals(table.Rows[step.RowIndex], step.Row)
                || !ReferenceEquals(CellAt(table, step.RowIndex, step.Column), step.Cell)
                || !ReferenceEquals(step.Row.RowContentControl, step.RowControl)
                || !ReferenceEquals(step.Cell.CellContentControl, step.CellControl)
                || !step.Cell.Paragraphs.SequenceEqual(step.Paragraphs)
                || !step.Cell.NestedTables.SequenceEqual(step.NestedTables)
                || !step.Cell.NestedTableParagraphOffsets.SequenceEqual(step.Offsets)
                || !ReferenceEquals(step.Cell.NestedTables[step.NestedIndex], step.Child)) throw Stale();
            table = step.Child;
        }
        return table;
    }
    internal bool SamePath(BodyTableParagraphOwnerPath other) => ReferenceEquals(_root, other._root)
        && _steps.Length == other._steps.Length && _steps.Zip(other._steps).All(pair =>
            ReferenceEquals(pair.First.Table, pair.Second.Table) && ReferenceEquals(pair.First.Row, pair.Second.Row)
            && pair.First.RowIndex == pair.Second.RowIndex && pair.First.Column == pair.Second.Column
            && ReferenceEquals(pair.First.Cell, pair.Second.Cell) && pair.First.NestedIndex == pair.Second.NestedIndex
            && ReferenceEquals(pair.First.Child, pair.Second.Child));
    internal void CaptureReplayOwnership(DocumentOwnershipCapture capture)
    {
        foreach (var step in _steps) capture.Cell(step.Table, step.Row, step.Cell);
    }
    internal Table ResolveReplay(TextDocument document, int tableIndex, DocumentOwnershipView view)
    {
        if (!ReferenceEquals(document, _document) || !ReferenceEquals(view.BlockAt(document, tableIndex), _root)) throw Stale();
        var table = _root;
        foreach (var step in _steps)
        {
            if (!ReferenceEquals(table, step.Table) || !step.Wrapper.SameOwner(view.Wrapper(table))
                || !ReferenceEquals(view.Read<TableRow>(table, "rows").ElementAtOrDefault(step.RowIndex), step.Row)
                || !ReferenceEquals(view.CellAt(table, step.RowIndex, step.Column), step.Cell)
                || !ReferenceEquals(view.Read<TableContentControl?>(step.Row, "control")[0], step.RowControl)
                || !ReferenceEquals(view.Read<TableContentControl?>(step.Cell, "control")[0], step.CellControl)
                || !view.Read<Paragraph>(step.Cell, "paragraphs").SequenceEqual(step.Paragraphs)
                || !view.Read<Table>(step.Cell, "tables").SequenceEqual(step.NestedTables)
                || !view.Read<int>(step.Cell, "offsets").SequenceEqual(step.Offsets)) throw Stale();
            table = step.Child;
        }
        return table;
    }
    internal void ValidateReplayAvailability(DocumentOwnershipView view)
    {
        foreach (var step in _steps)
        {
            var seen = new HashSet<BlockContentControl>(ReferenceEqualityComparer.Instance);
            for (var control = view.Read<BlockContentControl?>(step.Table, "block-control")[0]; control is not null; control = control.Parent)
                if (!seen.Add(control) || Locked(control.LockMode)) throw LockedError();
            if (Locked(view.Read<TableContentControl?>(step.Row, "control")[0]?.Properties.LockMode)
                || Locked(view.Read<TableContentControl?>(step.Cell, "control")[0]?.Properties.LockMode)) throw LockedError();
        }
    }
    internal void ValidateAvailability()
    {
        foreach (var step in _steps)
        {
            var seen = new HashSet<BlockContentControl>(ReferenceEqualityComparer.Instance);
            for (var control = step.Table.BlockContentControl; control is not null; control = control.Parent)
                if (!seen.Add(control) || Locked(control.LockMode)) throw LockedError();
            if (Locked(step.RowControl?.Properties.LockMode) || Locked(step.CellControl?.Properties.LockMode)) throw LockedError();
        }
    }
    private static void ValidateOrderedCell(TableCell cell)
    {
        if (cell.Paragraphs.Count == 0 || cell.NestedTableParagraphOffsets.Count > cell.NestedTables.Count)
            throw Stale();
        // Missing entries mean zero; retain the raw list as the captured ownership witness.
        // Validate only authored hints here, not an invented materialized list.
        var previous = 0;
        foreach (var offset in cell.NestedTableParagraphOffsets)
        {
            if (offset < previous || offset < 0 || offset >= cell.Paragraphs.Count) throw Stale();
            previous = offset;
        }
    }
    internal static TableCell? CellAt(Table table, int row, int column) => row >= 0 && row < table.Rows.Count
        && TableGridProjection.StartingAt(table.Rows[row], column) is { } projected ? projected.Cell : null;
    private static bool Locked(ContentControlLockMode? mode) => mode is ContentControlLockMode.ContentLocked or ContentControlLockMode.ControlAndContentLocked;
    private static InvalidOperationException Stale() => new("The nested body paragraph no longer has its original owner path.");
    private static InvalidOperationException LockedError() => new("An enclosing body table cell is locked against formatting edits.");
}
