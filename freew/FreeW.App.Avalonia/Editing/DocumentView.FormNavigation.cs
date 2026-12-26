using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private sealed record FormNavigationStop(
        int Block, int Row, int Column, int ParagraphIndex, TableParagraphAddress? NestedAddress,
        Paragraph Paragraph, int Start, int End);

    private List<FormNavigationStop> FormNavigationStops(Paragraph? caretParagraph, out int precedingStopCount)
    {
        var stops = new List<FormNavigationStop>();
        var preceding = -1;
        for (var block = 0; block < _doc.Blocks.Count; block++)
        {
            if (_doc.Blocks[block] is Paragraph paragraph)
                AddParagraph(paragraph, block, -1, -1, -1, null);
            else if (_doc.Blocks[block] is Table table)
                AddTable(table, block, null);
        }
        precedingStopCount = preceding;
        return stops;

        void AddTable(Table table, int block, Func<TableParagraphAddress, TableParagraphAddress>? prefix)
        {
            for (var row = 0; row < table.Rows.Count; row++)
            {
                var rowIndex = row;
                foreach (var projected in TableGridProjection.ProjectRow(table.Rows[row]))
                {
                    if (projected.Cell.VerticalMerge == VerticalMergeState.Continue)
                        continue;
                    var cellIndex = projected.CellIndex;
                    var cell = projected.Cell;
                    var nested = OrderedCellTables(cell);
                    for (var p = 0; p <= cell.Paragraphs.Count; p++)
                    {
                        foreach (var item in nested.Where(item => item.Offset == p))
                        {
                            var nestedIndex = item.Index;
                            AddTable(item.Table, block, child =>
                            {
                                var address = new TableParagraphAddress(rowIndex, cellIndex, -1, nestedIndex, child);
                                return prefix is null ? address : prefix(address);
                            });
                        }
                        if (p < cell.Paragraphs.Count)
                        {
                            var address = prefix?.Invoke(new TableParagraphAddress(rowIndex, cellIndex, p));
                            AddParagraph(cell.Paragraphs[p], block, rowIndex, projected.StartColumn, p, address);
                        }
                    }
                }
            }
        }

        void AddParagraph(Paragraph paragraph, int block, int row, int column, int index, TableParagraphAddress? address)
        {
            if (ReferenceEquals(paragraph, caretParagraph))
                preceding = stops.Count;
            var ranges = new List<(int Start, int End)>();
            foreach (var span in ContentControlSpans(paragraph))
                if (ContentControlInteractionPlanner.CanEditContentControlText(
                        paragraph.Runs[span.FirstRunIndex], RestrictEditingPolicy))
                    ranges.Add((span.Start, span.Start + span.Length));
            foreach (var span in LegacyFieldSpans(paragraph, block, row, column, index))
                if (LegacyFormFieldInteractionPlanner.IsTabStop(span.Run.ComplexField?.FormField, RestrictEditingPolicy))
                    ranges.Add((span.Start, span.End));
            foreach (var range in ranges.OrderBy(range => range.Start))
                stops.Add(new(block, row, column, index, address, paragraph, range.Start, range.End));
        }
    }

    private void NavigateFormStop(bool forward)
    {
        var paragraph = _nestedCaret is { } nested ? ResolveNestedParagraph(nested)
            : _cellCaret is { } cell ? GetCellParagraph(cell.TableBlock, cell.Row, cell.Col, cell.ParaIdx)
            : CurrentParagraph();
        var stops = FormNavigationStops(paragraph, out var preceding);
        if (stops.Count == 0)
            return;
        var offset = _nestedCaret?.Offset ?? _cellCaret?.Offset ?? _caret.Offset;
        var current = stops.FindIndex(stop => ReferenceEquals(stop.Paragraph, paragraph)
            && offset >= stop.Start && offset <= stop.End);
        if (current < 0)
        {
            var local = stops.Select((stop, index) => (stop, index))
                .Where(item => ReferenceEquals(item.stop.Paragraph, paragraph));
            var next = forward ? local.FirstOrDefault(item => item.stop.Start > offset)
                : local.LastOrDefault(item => item.stop.End < offset);
            if (next.stop is not null)
            {
                SelectFormStop(next.stop);
                return;
            }
            // A caret in ordinary text (or beyond this paragraph's fields) must
            // continue from its document position, not restart at the first field.
            if (preceding >= 0)
            {
                var localCount = local.Count();
                var target = forward ? preceding + localCount : preceding - 1;
                SelectFormStop(stops[(target + stops.Count) % stops.Count]);
                return;
            }
            current = forward ? -1 : 0;
        }
        SelectFormStop(stops[(current + (forward ? 1 : stops.Count - 1)) % stops.Count]);
    }

    private void SelectFormStop(FormNavigationStop target)
    {
        if (target.NestedAddress is { } address)
        {
            _cellCaret = null;
            _cellAnchor = null;
            _hfCaret = null;
            ClearCellBlockSelection();
            MoveNestedTo(new NestedCaretStop(target.Block, address, target.Paragraph, target.End, default, default), false);
            _nestedAnchor = target.Start;
        }
        else if (target.Row >= 0)
        {
            PlaceCaretInCell(target.Block, target.Row, target.Column, target.ParagraphIndex, target.End);
            _cellAnchor = (target.Block, target.Row, target.Column, target.ParagraphIndex, target.Start);
        }
        else
        {
            _nestedCaret = null;
            _cellCaret = null;
            _cellAnchor = null;
            _hfCaret = null;
            _caret = new DocPosition(target.Block, target.End);
            _selectionAnchor = new DocPosition(target.Block, target.Start);
        }
        InvalidateVisual();
        CaretMoved?.Invoke();
    }
}
