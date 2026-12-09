namespace FreeW.Core.Model;

public static partial class RevisionList
{
    // A row's first physical cell paragraph is its display anchor, never its mutation authority.
    // The existing ledger supplies exact story/table edges and rejects foreign physical aliases.
    private static IEnumerable<RowRevisionWitness> RowListingWitnesses(PropertiesOwnerLedger ledger, Paragraph[] paragraphs)
    {
        var ordinals = new Dictionary<Paragraph, int>(ReferenceEqualityComparer.Instance);
        for (var index = 0; index < paragraphs.Length; index++) ordinals.TryAdd(paragraphs[index], index);
        foreach (var owner in ledger.NavigationOccurrences)
        {
            var edge = owner.NavigationEdges().LastOrDefault(value => value.Kind == PropertiesEdgeKind.Row);
            if (edge is not { Owner: Table table, Value: TableRow row }
                || row.RowRevision is not (RevisionKind.Inserted or RevisionKind.Deleted)
                || row.Cells.Count == 0 || row.Cells[0].Paragraphs.Count == 0
                || !ReferenceEquals(owner.Paragraph, row.Cells[0].Paragraphs[0])
                || !UniqueRowParagraphs(ledger, row) || !ordinals.TryGetValue(owner.Paragraph, out var ordinal)) continue;
            yield return new(owner, table, row, edge.Index, ordinal);
        }
    }

    private static IEnumerable<Block> RowBlocks(TableRow row)
    {
        foreach (var cell in row.Cells)
        {
            foreach (var paragraph in cell.Paragraphs) yield return paragraph;
            foreach (var table in cell.NestedTables)
            {
                yield return table;
                foreach (var nested in table.Rows)
                    foreach (var block in RowBlocks(nested)) yield return block;
            }
        }
    }
    private static IEnumerable<Paragraph> RowParagraphs(TableRow row) => RowBlocks(row).OfType<Paragraph>();
    private static bool UniqueRowParagraphs(PropertiesOwnerLedger ledger, TableRow row) => ledger.IsValid
        && RowParagraphs(row).All(paragraph => ledger.Count(paragraph) == 1);

    internal sealed class RowRevisionWitness
    {
        internal ParagraphPropertiesOwner Owner { get; }
        internal Table Table { get; }
        internal TableRow Row { get; }
        internal int Index { get; }
        private readonly RevisionKind _kind;
        private readonly string? _author, _date;
        private readonly string _text;
        private readonly int _ordinal;
        private readonly DocumentOwnershipView _source;
        internal RowRevisionWitness(ParagraphPropertiesOwner owner, Table table, TableRow row, int index, int ordinal)
        {
            Owner = owner; Table = table; Row = row; Index = index;
            _kind = row.RowRevision; _author = row.RowRevisionAuthor; _date = row.RowRevisionDateXml; _ordinal = ordinal;
            _text = string.Join("\t", row.Cells.Select(cell => cell.PlainText));
            _source = CaptureValues(rowLocal: true);
        }
        internal RevisionEntry Entry() => new(_ordinal,
            _kind == RevisionKind.Inserted ? RevisionEntryKind.Insertion : RevisionEntryKind.Deletion,
            _author, _date, _text, Owner.Paragraph, null) { Target = RevisionEntryTarget.TableRow, RowWitness = this };
        internal bool Matches(RevisionEntry entry) => entry.Target == RevisionEntryTarget.TableRow && entry.Run is null && entry.BlockIndex == _ordinal
            && ReferenceEquals(entry.Paragraph, Owner.Paragraph) && entry.Text == _text
            && entry.Kind == (_kind == RevisionKind.Inserted ? RevisionEntryKind.Insertion : RevisionEntryKind.Deletion)
            && entry.Author == _author && entry.DateXml == _date && entry.PropertiesWitness is null && entry.GroupedWitness is null;
        internal bool SameSource(RowRevisionWitness other) => ReferenceEquals(Row, other.Row) && Owner.SameSource(other.Owner)
            && _kind == other._kind && _author == other._author && _date == other._date && _text == other._text;
        internal bool IsCurrent(TextDocument document, RevisionEntry entry)
        {
            if (!Matches(entry) || !Owner.IsNavigationPathCurrent(document)
                || Row.RowRevision != _kind || Row.RowRevisionAuthor != _author || Row.RowRevisionDateXml != _date) return false;
            try
            {
                _source.ValidateCurrent();
                return UniqueRowParagraphs(PropertiesOwnerLedger.Capture(document), Row);
            }
            catch (InvalidOperationException) { return false; }
        }
        internal bool Available(TextDocument document, bool accept, bool undo = false)
        {
            if (!ReferenceEquals(document, Owner.Document) || document.MarkedAsFinal
                || document.Protection.Mode != ProtectionMode.None && !(undo && document.Protection.Mode == ProtectionMode.TrackChangesOnly)
                || !Owner.Eligible || Owner.NavigationEdges().Any(edge => edge.Owner is HeaderFooter story && story.IsReadOnly)) return false;
            var drop = _kind == (accept ? RevisionKind.Deleted : RevisionKind.Inserted);
            bool Locked(ContentControlLockMode? mode) => ShapeTextSourceTarget.Locked(mode)
                || drop && mode == ContentControlLockMode.ControlLocked;
            if (!GroupedOwnerUnlocked(Owner)) return false;
            foreach (var block in RowBlocks(Row))
            {
                var seen = new HashSet<BlockContentControl>(ReferenceEqualityComparer.Instance);
                for (var control = block.BlockContentControl; control is not null; control = control.Parent)
                    if (!seen.Add(control) || Locked(control.LockMode)) return false;
                if (block is Paragraph paragraph && paragraph.Runs.Any(run => Locked(run.Control?.LockMode))) return false;
                if (block is Table nested && nested.Rows.Any(row => Locked(row.RowContentControl?.Properties.LockMode)
                    || row.Cells.Any(cell => Locked(cell.CellContentControl?.Properties.LockMode)))) return false;
            }
            if (Locked(Row.RowContentControl?.Properties.LockMode)
                || Row.Cells.Any(cell => Locked(cell.CellContentControl?.Properties.LockMode))) return false;
            return true;
        }
        internal bool CanMutate(TextDocument document, bool accept)
        {
            if (!Available(document, accept)) return false;
            try
            {
                // Removing one item cannot silently split a structural control's range.
                if (_kind == (accept ? RevisionKind.Deleted : RevisionKind.Inserted))
                    TableContentControlGroups.ValidateRange(Table.Rows, row => row.RowContentControl, Index, 1, Table);
                return true;
            }
            catch (InvalidOperationException) { return false; }
        }
        internal bool Resolve(TextDocument document, bool accept)
        {
            if (!CanMutate(document, accept)) return false;
            var edges = Owner.NavigationEdges();
            var story = edges.FirstOrDefault(edge => edge.Kind == PropertiesEdgeKind.StoryMode)?.Owner as HeaderFooter;
            var note = edges.FirstOrDefault(edge => edge.Kind == PropertiesEdgeKind.NoteMode)?.Value as NoteOrderedStory;
            if (_kind == (accept ? RevisionKind.Deleted : RevisionKind.Inserted))
            {
                if (story?.HasOrderedBlocks == true)
                    story.PrepareRowsSplice(story.ResolveTable(Table), Index, 1, Array.Empty<TableRow>()).Apply();
                else Table.Rows.RemoveAt(Index);
            }
            else { Row.RowRevision = RevisionKind.None; Row.RowRevisionAuthor = null; Row.RowRevisionDateXml = null; }
            if (story is { HasOrderedBlocks: false, Table: { } legacy })
            {
                story.Paragraphs.Clear();
                foreach (var row in legacy.Rows) foreach (var cell in row.Cells) story.Paragraphs.AddRange(cell.Paragraphs);
            }
            note?.RefreshRevisionAliases();
            return true;
        }
        private DocumentOwnershipView CaptureValues(bool rowLocal = false)
        {
            var capture = new DocumentOwnershipCapture();
            CaptureReplayValues(capture, rowLocal);
            return capture.Finish();
        }
        internal void CaptureReplayValues(DocumentOwnershipCapture capture, bool rowLocal = false)
        {
            capture.Add(Row, "review-row-values", () => [Row.RowRevision, Row.RowRevisionAuthor, Row.RowRevisionDateXml,
                Row.HeightPt, Row.HeightRule, Row.AllowBreakAcrossPages, Row.IsRepeatingHeader]);
            if (rowLocal)
            {
                // Discovery already has the exact indexed table/row path and alias ledger.
                // Do not copy every sibling row once per listed change. Accepted history
                // retains full table membership through the default replay capture below.
                capture.Add(Row, "cells", () => Row.Cells.Cast<object?>().ToArray());
                capture.Add(Row, "control", () => [Row.RowContentControl]);
                capture.Add(Row, "grid", () => [Row.GridBefore, Row.GridAfter]);
            }
            foreach (var cell in Row.Cells)
            {
                if (!rowLocal) capture.Cell(Table, Row, cell);
                else
                {
                    capture.Add(cell, "paragraphs", () => cell.Paragraphs.Cast<object?>().ToArray());
                    capture.Add(cell, "tables", () => cell.NestedTables.Cast<object?>().ToArray());
                    capture.Add(cell, "offsets", () => cell.NestedTableParagraphOffsets.Cast<object?>().ToArray());
                    capture.Add(cell, "control", () => [cell.CellContentControl]);
                    capture.Add(cell, "span", () => [cell.GridSpan, cell.VerticalMerge]);
                }
                capture.Add(cell, "review-cell-values", () => [cell.PreferredWidth, cell.VerticalAlignment, cell.Margins,
                    cell.Borders, cell.ShadingColorHex, cell.TextDirection, cell.WrapText, cell.FitText]);
                foreach (var paragraph in cell.Paragraphs) capture.Block(paragraph);
                foreach (var table in cell.NestedTables) capture.Block(table);
            }
        }
        internal RowRevisionAppliedBoundary SealAppliedBoundary() => new(this, CaptureValues());

        internal sealed class RowRevisionAppliedBoundary
        {
            private readonly RowRevisionWitness _source;
            private readonly DocumentOwnershipView _values;
            private readonly (PropertiesEdge Edge, object? Value)[] _parent;
            private readonly (Paragraph Paragraph, int Count)[] _counts;
            internal RowRevisionAppliedBoundary(RowRevisionWitness source, DocumentOwnershipView values)
            {
                _source = source; _values = values;
                var path = source.Owner.NavigationEdges();
                var ownRow = Array.FindLastIndex(path, edge => edge.Kind == PropertiesEdgeKind.Row && ReferenceEquals(edge.Value, source.Row));
                _parent = path.Take(ownRow).Select(edge => (edge, edge.Read())).ToArray();
                var ledger = PropertiesOwnerLedger.Capture(source.Owner.Document);
                _counts = RowParagraphs(source.Row).Select(paragraph => (paragraph, ledger.Count(paragraph))).ToArray();
            }
            internal bool IsCurrent(TextDocument document)
            {
                try
                {
                    if (!ReferenceEquals(document, _source.Owner.Document)
                        || _parent.Any(item => !PropertiesEdge.SameValue(item.Value, item.Edge.Read()))) return false;
                    _values.ValidateCurrent();
                    var ledger = PropertiesOwnerLedger.Capture(document);
                    return ledger.IsValid && _counts.All(item => ledger.Count(item.Paragraph) == item.Count);
                }
                catch (InvalidOperationException) { return false; }
            }
        }
    }
}
