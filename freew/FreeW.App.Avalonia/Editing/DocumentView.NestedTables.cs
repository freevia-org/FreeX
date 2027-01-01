using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using FreeW.App.Presentation.Editing;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private readonly record struct NestedCellStep(int Row, int Cell, int TableIndex);
    private sealed record NestedCaretStop(int Block, TableParagraphAddress Address, Paragraph Paragraph,
        int Offset, Rect Caret, Rect Cell, bool Bidi = false);
    private readonly List<NestedCaretStop> _nestedCaretStops = new();
    private sealed record NestedAutomationCell(int Block, IReadOnlyList<NestedCellStep> Path, int Row, int Column, Rect Bounds);
    private sealed record NestedAutomationText(Paragraph Paragraph, int Start, int Length, Rect Bounds);
    private readonly List<NestedAutomationCell> _nestedAutomationCells = new();
    private readonly List<NestedAutomationText> _nestedAutomationText = new();
    private sealed record NestedLink(Rect Bounds, LinkInfo Link);
    private readonly List<NestedLink> _nestedLinks = new();
    private sealed record NestedNoteReference(Rect Bounds, bool Footnote, int Id);
    private readonly List<NestedNoteReference> _nestedNoteReferences = new();
    private sealed record NestedEquationVisual(int Block, TableParagraphAddress Address, Paragraph Paragraph,
        int Offset, Rect Bounds, Rect Cell, Equation Equation, EquationVisualPlan Plan, RunFormatting Format);
    private readonly List<NestedEquationVisual> _nestedEquationVisuals = new();
    private sealed record NestedBidiVisual(double X, double Y, BidiLine Line, string Text,
        IReadOnlyList<Cell> Cells, Paragraph Paragraph, int StartOffset, double Height,
        (double Top, double Bottom)? Clip);
    private readonly List<NestedBidiVisual> _nestedBidiVisuals = new();
    private sealed record NestedBidiShape(BidiLine Line, string Text, IReadOnlyList<Cell> Cells, int StartOffset);
    private NestedCaretStop? _nestedCaret;
    private NestedCaretStop? _nestedBlockAnchor;
    private IPointer? _nestedDragPointer;
    private int _nestedAnchor;
    private int? _nestedAnchorParagraph;
    private RunFormatting? _nestedPendingFormat;
    private double? _nestedPreferredX;
    private enum NestedTableMutation { RowBefore, RowAfter, DeleteRow, ColumnBefore, ColumnAfter, DeleteColumn }

    private bool EditNestedTableTarget(Action<int, TableParagraphAddress> edit)
    {
        if (_nestedCaret is not { } caret) return false;
        if (ResolveNestedParagraph(caret) is null) return true;
        edit(caret.Block, caret.Address);
        InvalidateLayoutAndVisual();
        return true;
    }

    private bool EditNestedCellRange(Action<int, TableParagraphAddress, TableParagraphAddress> edit)
    {
        if (_nestedBlockAnchor is not { } anchor)
            return false;
        if (_nestedCaret is { } active && SameNestedTable(anchor, active))
        {
            edit(anchor.Block, anchor.Address, active.Address);
            InvalidateLayoutAndVisual();
        }
        return true;
    }

    private void MutateNestedTable(NestedTableMutation mutation)
    {
        if (_nestedCaret is not { } caret || ResolveNestedTable(caret) is not { } table) return;
        var leaf = NestedLeaf(caret.Address);
        var row = leaf.RowIndex;
        var column = TableGridProjection.StartColumn(table.Rows[row], leaf.CellIndex);
        var span = TableGridProjection.NormalizeSpan(table.Rows[row].Cells[leaf.CellIndex].GridSpan);
        var width = TableGridProjection.RowWidth(table.Rows[0]);
        if (mutation == NestedTableMutation.DeleteRow && table.Rows.Count <= 1
            || mutation == NestedTableMutation.DeleteColumn && width <= 1) return;
        var targetRow = row;
        var targetColumn = column;
        IDocumentCommand command = mutation switch
        {
            NestedTableMutation.RowBefore => new InsertTableRowCommand(caret.Block, row, caret.Address),
            NestedTableMutation.RowAfter => new InsertTableRowCommand(caret.Block, row + 1, caret.Address),
            NestedTableMutation.DeleteRow => new DeleteTableRowCommand(caret.Block, row, caret.Address),
            NestedTableMutation.ColumnBefore => new InsertTableColumnCommand(caret.Block, column, caret.Address),
            NestedTableMutation.ColumnAfter => new InsertTableColumnCommand(caret.Block, column + span, caret.Address),
            _ => new DeleteTableColumnCommand(caret.Block, column, caret.Address),
        };
        MutationBus.Execute(command);
        if (mutation == NestedTableMutation.RowAfter) targetRow++;
        if (mutation == NestedTableMutation.ColumnAfter) targetColumn += span;
        targetRow = Math.Clamp(targetRow, 0, table.Rows.Count - 1);
        var target = TableGridProjection.At(table.Rows[targetRow], targetColumn)
            ?? TableGridProjection.At(table.Rows[targetRow], Math.Max(0, targetColumn - 1));
        if (target is { } projected && projected.Cell.Paragraphs.Count > 0)
        {
            var address = WithNestedCell(caret.Address, targetRow, projected.CellIndex);
            _nestedCaret = caret with { Address = address, Paragraph = projected.Cell.Paragraphs[0], Offset = 0 };
            _nestedAnchor = 0;
        }
        else _nestedCaret = null;
        _nestedAnchorParagraph = null;
        _nestedPendingFormat = null;
        InvalidateLayoutAndVisual();
        CaretMoved?.Invoke();
    }

    private static IReadOnlyList<(int Offset, Table Table, int Index)> OrderedCellTables(TableCell cell) =>
        Enumerable.Range(0, cell.NestedTables.Count)
            .Select(index => (Offset: index < cell.NestedTableParagraphOffsets.Count
                ? Math.Clamp(cell.NestedTableParagraphOffsets[index], 0, cell.Paragraphs.Count)
                : 0, Table: cell.NestedTables[index], Index: index))
            .OrderBy(item => item.Offset)
            .ThenBy(item => item.Index)
            .Select(item => (item.Offset, item.Table, item.Index))
            .ToArray();

    private double NestedTablesHeight(TableCell cell, int blockIndex, double width) =>
        OrderedCellTables(cell).Sum(item => LayoutNestedTable(item.Table, blockIndex, 0, 0, width, false, 0));

    private sealed record NestedRowGroup(int Start, int End, double Height);
    private sealed record NestedTableFlow(IReadOnlyList<double> RowHeights, IReadOnlyList<NestedRowGroup> Groups);

    private NestedTableFlow MeasureNestedTableFlow(Table table, int blockIndex, double width)
    {
        var heights = new List<double>();
        LayoutNestedTable(table, blockIndex, 0, 0, width, false, 0, measuredRowHeights: heights);
        var groups = new List<NestedRowGroup>();
        for (var start = 0; start < heights.Count;)
        {
            var end = start;
            for (var row = start; row <= end; row++)
            {
                foreach (var cell in TableGridProjection.ProjectRow(table.Rows[row]))
                    if (cell.Cell.VerticalMerge == VerticalMergeState.Restart)
                        end = Math.Max(end, ResolveVerticalMergeEndRow(table, row, cell.StartColumn));
            }
            groups.Add(new(start, end, heights.Skip(start).Take(end - start + 1).Sum()));
            start = end + 1;
        }
        return new(heights, groups);
    }

    private double LayoutNestedTable(Table table, int blockIndex, double left, double top, double width, bool paint, int depth,
        IReadOnlyList<NestedCellStep>? path = null, (double Top, double Bottom)? clip = null,
        List<double>? measuredRowHeights = null, IReadOnlyList<(double XShift, double Y)>? rowPositions = null)
    {
        // Bound recursion even for malformed or cyclic in-memory documents.
        if (depth >= 32)
            return 0;

        var columns = Math.Max(1, table.ColumnCount);
        var importedStyle = ResolveImportedTableStyle(table);
        var availableWidth = Math.Max(10, width);
        var requestedWidth = table.PreferredWidthPt is > 0
            ? Math.Min(availableWidth, table.PreferredWidthPt.Value * PxPerPoint) : availableWidth;
        var widths = ComputeColumnWidths(table, columns, requestedWidth);
        var slack = Math.Max(0, availableWidth - widths.Sum());
        left += table.Alignment switch
        {
            TableAlignment.Center => slack / 2,
            TableAlignment.Right => slack,
            _ => Math.Clamp((table.IndentFromLeftPt ?? 0) * PxPerPoint, 0, slack)
        };
        var offsets = new double[columns + 1];
        for (var index = 0; index < columns; index++)
            offsets[index + 1] = offsets[index] + widths[index];

        var rowHeights = new double[table.Rows.Count];
        var measuredRows = new List<List<(TableCell Cell, int Index, int Column, double X, double Width,
            double LeftPad, double TopPad, double InnerWidth, double RequiredHeight)>>();
        for (var rowIndex = 0; rowIndex < table.Rows.Count; rowIndex++)
        {
            var row = table.Rows[rowIndex];
            var cells = new List<(TableCell Cell, int Index, int Column, double X, double Width,
                double LeftPad, double TopPad, double InnerWidth, double RequiredHeight)>();
            var rowHeight = Build("Ag", RunFormatting.Default).Height;
            foreach (var projected in TableGridProjection.ProjectRow(row))
            {
                if (projected.StartColumn >= columns || projected.Cell.VerticalMerge == VerticalMergeState.Continue)
                    continue;
                var span = TableGridProjection.SpanWithinWidth(projected, columns);
                var cellWidth = offsets[projected.StartColumn + span] - offsets[projected.StartColumn];
                var margins = projected.Cell.Margins ?? table.DefaultCellMargins ?? TableCellMargins.Default;
                var innerWidth = Math.Max(10, cellWidth - (margins.LeftPt + margins.RightPt) * PxPerPoint);
                var cellStyle = ResolveImportedCellStyle(importedStyle, table, rowIndex, projected.StartColumn, span, columns);
                var height = LayoutNestedCell(projected.Cell, blockIndex, 0, 0, innerWidth, false, depth,
                    tableStyle: cellStyle)
                    + (margins.TopPt + margins.BottomPt) * PxPerPoint;
                if (projected.Cell.VerticalMerge != VerticalMergeState.Restart)
                    rowHeight = Math.Max(rowHeight, height);
                cells.Add((projected.Cell, projected.CellIndex, projected.StartColumn,
                    left + offsets[projected.StartColumn], cellWidth,
                    margins.LeftPt * PxPerPoint, margins.TopPt * PxPerPoint, innerWidth, height));
            }
            rowHeights[rowIndex] = ApplyAuthoredTableRowHeight(row, rowHeight);
            measuredRows.Add(cells);
        }

        // A restart's content belongs to the entire span, not just its first row.
        // Grow the last non-exact row only when the combined region is too short.
        for (var rowIndex = 0; rowIndex < measuredRows.Count; rowIndex++)
        {
            foreach (var cell in measuredRows[rowIndex].Where(cell => cell.Cell.VerticalMerge == VerticalMergeState.Restart))
            {
                var regionHeight = TableCellVerticalLayoutPlanner.ResolveRegionHeight(table, rowHeights, rowIndex, cell.Column);
                var deficit = cell.RequiredHeight - regionHeight;
                if (deficit <= 0)
                    continue;
                var endRow = ResolveVerticalMergeEndRow(table, rowIndex, cell.Column);
                for (var target = endRow; target >= rowIndex; target--)
                {
                    if (table.Rows[target].HeightRule == TableRowHeightRule.Exact)
                        continue;
                    rowHeights[target] += deficit;
                    break;
                }
            }
        }

        measuredRowHeights?.AddRange(rowHeights);
        var y = top;
        for (var rowIndex = 0; rowIndex < measuredRows.Count; rowIndex++)
        {
            var row = table.Rows[rowIndex];
            var paintY = rowPositions is null ? y : rowPositions[rowIndex].Y;
            var xShift = rowPositions is null ? 0 : rowPositions[rowIndex].XShift;
            if (paint)
            {
                foreach (var cell in measuredRows[rowIndex])
                {
                    var hasTableBorders = table.Formatting.Borders && table.Borders is not null;
                    var startColumn = TableGridProjection.StartColumn(row, cell.Index);
                    var endColumn = Math.Min(columns - 1, startColumn + TableGridProjection.NormalizeSpan(cell.Cell.GridSpan) - 1);
                    var border = TableCellBorderVisualPlanner.BuildForStyledTableCell(table, importedStyle, cell.Cell.Borders,
                        rowIndex, ResolveVerticalMergeEndRow(table, rowIndex, cell.Column), startColumn, endColumn,
                        columns, PxPerPoint);
                    var regionHeight = TableCellVerticalLayoutPlanner.ResolveRegionHeight(table, rowHeights, rowIndex, cell.Column);
                    var rect = new Rect(cell.X + xShift, paintY, cell.Width, regionHeight);
                    if (path is not null)
                        _nestedAutomationCells.Add(new(blockIndex, path, rowIndex, cell.Column, rect));
                    var fill = DocumentViewLayoutPlanner.BuildTableCellEffectiveFillPlan(table, rowIndex, cell.Index,
                        TableGridProjection.StartColumn(row, cell.Index), cell.Cell.GridSpan, columns);
                    _rects.Add(new TableSurface(rect, ParseSolidBrush(fill.EffectiveFillHex),
                        !hasTableBorders && !border.HasExplicitBorders && (table.Formatting.Borders || _showTableGridlines),
                        border.HasVisibleEdges || border.HasVisibleDiagonals || border.HasExplicitBorders ? border : null,
                        clip is { } inherited ? (inherited.Top - rect.Top, inherited.Bottom - rect.Top) : null));
                    var margins = cell.Cell.Margins ?? table.DefaultCellMargins ?? TableCellMargins.Default;
                    var offset = TableCellVerticalLayoutPlanner.ResolveContentOffset(cell.Cell.VerticalAlignment,
                        regionHeight, cell.RequiredHeight - (margins.TopPt + margins.BottomPt) * PxPerPoint,
                        (margins.TopPt + margins.BottomPt) * PxPerPoint / 2);
                    var cellClip = clip;
                    if (row.HeightRule == TableRowHeightRule.Exact && row.HeightPt is > 0)
                    {
                        var topBound = paintY + cell.TopPad;
                        var bottomBound = Math.Max(topBound, paintY + regionHeight - margins.BottomPt * PxPerPoint);
                        cellClip = cellClip is { } outer
                            ? (Math.Max(topBound, outer.Top), Math.Min(bottomBound, outer.Bottom))
                            : (topBound, bottomBound);
                    }
                    var hitRect = cellClip is { } bounds
                        ? new Rect(rect.X, Math.Max(rect.Top, bounds.Top), rect.Width,
                            Math.Max(0, Math.Min(rect.Bottom, bounds.Bottom) - Math.Max(rect.Top, bounds.Top)))
                        : rect;
                    LayoutNestedCell(cell.Cell, blockIndex, cell.X + xShift + cell.LeftPad, paintY + cell.TopPad + offset,
                        cell.InnerWidth, true, depth, path, rowIndex, cell.Index, hitRect, cellClip,
                        ResolveImportedCellStyle(importedStyle, table, rowIndex,
                            TableGridProjection.StartColumn(row, cell.Index),
                            Math.Min(TableGridProjection.NormalizeSpan(cell.Cell.GridSpan),
                                columns - TableGridProjection.StartColumn(row, cell.Index)), columns));
                }
            }
            y += rowHeights[rowIndex];
        }
        return y - top;
    }

    private double LayoutNestedCell(TableCell cell, int blockIndex, double left, double top, double width, bool paint, int depth,
        IReadOnlyList<NestedCellStep>? path = null, int row = 0, int cellIndex = 0, Rect cellRect = default,
        (double Top, double Bottom)? clip = null, ImportedTableStyleCellFormat? tableStyle = null)
    {
        var tables = OrderedCellTables(cell);
        var nestedIndex = 0;
        var y = top;
        for (var paragraphIndex = 0; paragraphIndex <= cell.Paragraphs.Count; paragraphIndex++)
        {
            while (nestedIndex < tables.Count && tables[nestedIndex].Offset <= paragraphIndex)
            {
                var nested = tables[nestedIndex++];
                var childPath = path?.Append(new NestedCellStep(row, cellIndex, nested.Index)).ToArray();
                y += LayoutNestedTable(nested.Table, blockIndex, left, y, width, paint, depth + 1, childPath, clip);
            }
            if (paragraphIndex == cell.Paragraphs.Count)
                break;

            var paragraph = cell.Paragraphs[paragraphIndex];
            var fmt = paragraph.Runs.Count > 0
                ? ResolveCellRunFmt(paragraph.Runs[0], paragraph, false, tableStyle) : RunFormatting.Default;
            var spacing = ResolveParagraphFmt(paragraph);
            var address = paint && path is not null
                ? NestedParagraphAddress(path, row, cellIndex, paragraphIndex) : null;
            var text = paragraph.PlainText;
            var caretBoundaries = address is null ? null
                : System.Globalization.StringInfo.ParseCombiningCharacters(text).ToHashSet();
            caretBoundaries?.Add(text.Length);
            var formOffsets = new Dictionary<int, int>();
            var runStarts = new int[paragraph.Runs.Count];
            for (var i = 1; i < runStarts.Length; i++)
                runStarts[i] = runStarts[i - 1] + paragraph.Runs[i - 1].Text.Length;
            bool IsCaretBoundary(int position) => caretBoundaries?.Contains(position) == true;
            var offset = 0;
            if (spacing.SpaceBeforeIsSet)
                y += Math.Max(0, spacing.SpaceBeforePt) * PxPerPoint;
            var lines = WrapCellLines(blockIndex, paragraph, fmt, width, useRunFormatting: true, tableStyle: tableStyle);
            for (var lineIndex = 0; lineIndex < lines.Count; lineIndex++)
            {
                var line = lines[lineIndex];
                if (line.Items.Count == 0 && line.SourceStart >= 0)
                    offset = line.SourceStart;
                var caretTop = clip is { } caretBounds ? Math.Max(y, caretBounds.Top) : y;
                var caretBottom = clip is { } limit ? Math.Min(y + line.Height, limit.Bottom) : y + line.Height;
                var visibleCaretHeight = Math.Max(0, caretBottom - caretTop);
                Rect VisibleBounds(double x, double width) => new(x, caretTop, width, visibleCaretHeight);
                var bidi = address is null ? null : ShapeNestedBidiLine(paragraph, line.Items, spacing.Rtl, tableStyle);
                var lineWidth = bidi?.Line.Layout.WidthIncludingTrailingWhitespace ?? line.Items.Sum(item => item.Width);
                var remaining = Math.Max(0, width - lineWidth);
                var alignment = spacing.Rtl && !spacing.AlignmentIsSet
                    ? FreeW.Core.Model.TextAlignment.Right : spacing.Alignment;
                var x = left + (alignment == FreeW.Core.Model.TextAlignment.Center ? remaining / 2
                    : alignment == FreeW.Core.Model.TextAlignment.Right ? remaining : 0);
                if (bidi is not null && address is not null)
                {
                    if (paint)
                    {
                        _nestedBidiVisuals.Add(new(x, y, bidi.Line, bidi.Text, bidi.Cells,
                            paragraph, bidi.StartOffset, line.Height,
                            clip is { } visualClip ? (visualClip.Top - y, visualClip.Bottom - y) : null));
                        foreach (var element in bidi.Line.Elements)
                        {
                            if (element.Width > 0 && visibleCaretHeight > 0)
                                _nestedAutomationText.Add(new(paragraph, bidi.StartOffset + element.Start, element.Length,
                                    VisibleBounds(x + element.X, element.Width)));
                            if (element.Width > 0 && visibleCaretHeight > 0 && bidi.Cells[element.Start].Link is { HasTarget: true } link)
                                _nestedLinks.Add(new(VisibleBounds(x + element.X, element.Width), link));
                            var caretX = x + element.X + (element.Rtl ? element.Width : 0);
                            if (visibleCaretHeight > 0 && IsCaretBoundary(bidi.StartOffset + element.Start))
                                _nestedCaretStops.Add(new(blockIndex, address, paragraph,
                                    bidi.StartOffset + element.Start, new Rect(caretX, caretTop, 0, visibleCaretHeight), cellRect, true));
                        }
                        var last = bidi.Line.Elements[^1];
                        var endX = x + last.X + (last.Rtl ? 0 : last.Width);
                        if (visibleCaretHeight > 0 && IsCaretBoundary(bidi.StartOffset + bidi.Text.Length))
                            _nestedCaretStops.Add(new(blockIndex, address, paragraph, bidi.StartOffset + bidi.Text.Length,
                                new Rect(endX, caretTop, 0, visibleCaretHeight), cellRect, true));
                    }
                    y += line.Height;
                    continue;
                }
                foreach (var item in line.Items)
                {
                    var run = paragraph.Runs[item.RunIndex];
                    var editableForm = run.ComplexField?.FormField is not null;
                    var owner = !editableForm && (run.ComplexField is not null || run.FieldKind != RunFieldKind.None)
                        ? runStarts[item.RunIndex] : -1;
                    var caret = CellTextSourceBoundary.ForCaret(item.SourceStart, item.SourceEnd, owner);
                    if (editableForm)
                    {
                        // Wrapped field display boundaries are atomic; legacy form results remain editable.
                        var index = formOffsets.GetValueOrDefault(item.RunIndex);
                        while (index < run.Text.Length && run.Text[index] is '\r' or '\n')
                            index++;
                        var start = runStarts[item.RunIndex] + Math.Min(index, run.Text.Length);
                        var end = runStarts[item.RunIndex] + Math.Min(index + 1, run.Text.Length);
                        caret = (start, end);
                        formOffsets[item.RunIndex] = index + 1;
                    }
                    if (caret.Start >= 0)
                        offset = caret.Start;
                    if (address is not null && IsCaretBoundary(offset) && visibleCaretHeight > 0)
                        _nestedCaretStops.Add(new(blockIndex, address, paragraph, offset, new Rect(x, caretTop, 0, visibleCaretHeight), cellRect));
                    if (paint && address is not null && item.Equation is { } equation && item.EquationPlan is { } plan)
                        _nestedEquationVisuals.Add(new(blockIndex, address, paragraph, offset,
                            new Rect(x, y, item.Width, line.Height), cellRect, equation, plan,
                            ResolveCellRunFmt(paragraph.Runs[item.RunIndex], paragraph, false, tableStyle)));
                    else if (paint && !item.Hidden && item.EmbeddedObject is null && !item.IsHardBreak
                        && !item.IsTextElementContinuation)
                    {
                        if (address is not null && item.Width > 0 && visibleCaretHeight > 0
                            && CurrentReviewDisplayPolicy.RevisionDecision(run.Revision).IsTextVisible
                            && (run.FootnoteId ?? run.EndnoteId) is { } noteId)
                            _nestedNoteReferences.Add(new(VisibleBounds(x, item.Width), run.FootnoteId is not null, noteId));
                        // Field display fragments share the authored run's range, even when
                        // their displayed characters have no interior editable boundary.
                        var textStart = editableForm ? caret.Start : owner >= 0 ? owner : item.SourceStart;
                        var textLength = owner >= 0 ? run.Text.Length : item.TextElement?.Length ?? item.SourceLength;
                        if (item.Width > 0 && visibleCaretHeight > 0 && textStart >= 0 && textLength > 0)
                            _nestedAutomationText.Add(new(paragraph, textStart, textLength, VisibleBounds(x, item.Width)));
                        var format = ResolveCellRunFmt(run, paragraph, false, tableStyle);
                        if (HfRunLink(run) is { } link)
                        {
                            format = format with
                            {
                                ColorHex = string.IsNullOrWhiteSpace(format.ColorHex) ? HyperlinkColorHex : format.ColorHex,
                                Underline = true
                            };
                            if (item.Width > 0 && visibleCaretHeight > 0)
                            {
                                var bounds = VisibleBounds(x, item.Width);
                                if (_nestedLinks.Count > 0 && _nestedLinks[^1] is { } previous
                                    && previous.Link == link && previous.Bounds.Y == bounds.Y
                                    && previous.Bounds.Height == bounds.Height && Math.Abs(previous.Bounds.Right - x) < 0.01)
                                    _nestedLinks[^1] = previous with
                                    {
                                        Bounds = new Rect(previous.Bounds.X, bounds.Y, previous.Bounds.Width + item.Width, bounds.Height)
                                    };
                                else
                                    _nestedLinks.Add(new(bounds, link));
                            }
                        }
                        _markers.Add(new TextMarker(x, y, item.TextElement ?? item.Ch.ToString(), format,
                            clip is { } markerClip ? (markerClip.Top - y, markerClip.Bottom - y) : null, line.Height));
                    }
                    offset = caret.End;
                    x += item.Width;
                }
                // Hard breaks are not returned as painted items, and fields can display text
                // of a different length than their cached source. Keep stops in model offsets.
                if (lineIndex == lines.Count - 1)
                    offset = paragraph.Runs.Sum(run => run.Text.Length);
                if (address is not null && IsCaretBoundary(offset) && visibleCaretHeight > 0)
                    _nestedCaretStops.Add(new(blockIndex, address, paragraph, offset, new Rect(x, caretTop, 0, visibleCaretHeight), cellRect));
                y += line.Height;
            }
            if (spacing.SpaceAfterIsSet)
                y += Math.Max(0, spacing.SpaceAfterPt) * PxPerPoint;
        }
        return y - top;
    }

    private NestedBidiShape? ShapeNestedBidiLine(Paragraph paragraph, IReadOnlyList<CellWrappedItem> items, bool rtl,
        ImportedTableStyleCellFormat? tableStyle)
    {
        if (items.Count == 0 || items.Any(item => item.Hidden || item.IsHardBreak
            || item.EmbeddedObject is not null || item.Equation is not null || item.Control is not null
            || item.SourceLength != 1))
            return null;
        var cells = new Cell[items.Count];
        var index = 0;
        foreach (var item in items)
        {
            var run = paragraph.Runs[item.RunIndex];
            if (run.FieldKind != RunFieldKind.None || run.ComplexField is not null)
                return null;
            var format = ResolveCellRunFmt(run, paragraph, false, tableStyle);
            LinkInfo? link = !string.IsNullOrEmpty(run.HyperlinkUrl) || !string.IsNullOrEmpty(run.HyperlinkAnchor)
                ? new LinkInfo(run.HyperlinkUrl, run.HyperlinkAnchor, run.HyperlinkTooltip) : null;
            cells[index++] = new Cell(item.Ch, format, CommentId: run.CommentId, Revision: run.Revision,
                RevisionAuthor: run.RevisionAuthor, Link: link, FormatRevision: run.FormatRevision,
                FootnoteId: run.FootnoteId, EndnoteId: run.EndnoteId);
        }
        if (!CanShapeBidi(cells, 0, cells.Length, rtl))
            return null;
        var text = new string(items.Select(item => item.Ch).ToArray());
        var line = ShapeBidiLine(cells, 0, cells.Length, rtl);
        return new NestedBidiShape(line, text, cells, items[0].SourceStart);
    }

    private static TableParagraphAddress NestedParagraphAddress(IReadOnlyList<NestedCellStep> path, int row, int cell, int paragraph)
    {
        var address = new TableParagraphAddress(row, cell, paragraph);
        for (var index = path.Count - 1; index >= 0; index--)
        {
            var step = path[index];
            address = new TableParagraphAddress(step.Row, step.Cell, 0, step.TableIndex, address);
        }
        return address;
    }

    private NestedCaretStop? FindNestedParagraph(Paragraph paragraph, int offset)
    {
        for (var block = 0; block < _doc.Blocks.Count; block++)
        {
            if (_doc.Blocks[block] is not Table table) continue;
            var found = Visit(table, block, Array.Empty<NestedCellStep>());
            if (found is not null) return found;
        }
        return null;

        NestedCaretStop? Visit(Table table, int block, IReadOnlyList<NestedCellStep> path)
        {
            if (path.Count > 64) return null;
            for (var row = 0; row < table.Rows.Count; row++)
            for (var cellIndex = 0; cellIndex < table.Rows[row].Cells.Count; cellIndex++)
            {
                var cell = table.Rows[row].Cells[cellIndex];
                if (path.Count > 0)
                {
                    var index = cell.Paragraphs.FindIndex(p => ReferenceEquals(p, paragraph));
                    if (index >= 0) return new(block, NestedParagraphAddress(path, row, cellIndex, index),
                        paragraph, offset, default, default);
                }
                for (var nested = 0; nested < cell.NestedTables.Count; nested++)
                {
                    var found = Visit(cell.NestedTables[nested], block,
                        path.Append(new NestedCellStep(row, cellIndex, nested)).ToArray());
                    if (found is not null) return found;
                }
            }
            return null;
        }
    }

    private static bool IsNestedTextParagraph(Paragraph paragraph) =>
        paragraph.Runs.All(run => (!RevisionEditPlanner.RunCarriesNonTextContent(run) || run.Equation is not null)
            && !run.IsPageBreak && !run.IsColumnBreak);

    private Paragraph? ResolveNestedParagraph(NestedCaretStop stop)
    {
        if (stop.Block < 0 || stop.Block >= _doc.Blocks.Count || _doc.Blocks[stop.Block] is not Table table)
            return null;
        var address = stop.Address;
        while (true)
        {
            if (address.RowIndex < 0 || address.RowIndex >= table.Rows.Count || address.CellIndex < 0
                || address.CellIndex >= table.Rows[address.RowIndex].Cells.Count)
                return null;
            var cell = table.Rows[address.RowIndex].Cells[address.CellIndex];
            if (address.NestedTableIndex is { } nested && address.NestedParagraph is { } next)
            {
                if (nested < 0 || nested >= cell.NestedTables.Count)
                    return null;
                table = cell.NestedTables[nested];
                address = next;
                continue;
            }
            return address.NestedTableIndex is null && address.NestedParagraph is null
                && address.ParagraphIndex >= 0 && address.ParagraphIndex < cell.Paragraphs.Count
                && ReferenceEquals(cell.Paragraphs[address.ParagraphIndex], stop.Paragraph)
                ? stop.Paragraph : null;
        }
    }

    private void MoveNestedCaretStops(Func<double, double, Point> move)
    {
        for (var index = 0; index < _nestedAutomationCells.Count; index++)
        {
            var cell = _nestedAutomationCells[index];
            var point = move(cell.Bounds.X, cell.Bounds.Y);
            _nestedAutomationCells[index] = cell with { Bounds = new Rect(point.X, point.Y, cell.Bounds.Width, cell.Bounds.Height) };
        }
        for (var index = 0; index < _nestedAutomationText.Count; index++)
        {
            var text = _nestedAutomationText[index];
            var point = move(text.Bounds.X, text.Bounds.Y);
            _nestedAutomationText[index] = text with { Bounds = new Rect(point.X, point.Y, text.Bounds.Width, text.Bounds.Height) };
        }
        for (var index = 0; index < _nestedBidiVisuals.Count; index++)
        {
            var visual = _nestedBidiVisuals[index];
            var point = move(visual.X, visual.Y);
            _nestedBidiVisuals[index] = visual with { X = point.X, Y = point.Y };
        }
        for (var index = 0; index < _nestedLinks.Count; index++)
        {
            var link = _nestedLinks[index];
            var point = move(link.Bounds.X, link.Bounds.Y);
            _nestedLinks[index] = link with { Bounds = new Rect(point.X, point.Y, link.Bounds.Width, link.Bounds.Height) };
        }
        for (var index = 0; index < _nestedNoteReferences.Count; index++)
        {
            var note = _nestedNoteReferences[index];
            var point = move(note.Bounds.X, note.Bounds.Y);
            _nestedNoteReferences[index] = note with { Bounds = new Rect(point.X, point.Y, note.Bounds.Width, note.Bounds.Height) };
        }
        for (var index = 0; index < _nestedEquationVisuals.Count; index++)
        {
            var visual = _nestedEquationVisuals[index];
            var point = move(visual.Bounds.X, visual.Bounds.Y);
            var cell = move(visual.Cell.X, visual.Cell.Y);
            _nestedEquationVisuals[index] = visual with
            {
                Bounds = new Rect(point.X, point.Y, visual.Bounds.Width, visual.Bounds.Height),
                Cell = new Rect(cell.X, cell.Y, visual.Cell.Width, visual.Cell.Height)
            };
        }
        for (var index = 0; index < _nestedCaretStops.Count; index++)
        {
            var stop = _nestedCaretStops[index];
            var point = move(stop.Caret.X, stop.Caret.Y);
            var cell = move(stop.Cell.X, stop.Cell.Y);
            _nestedCaretStops[index] = stop with
            {
                Caret = new Rect(point.X, point.Y, 0, stop.Caret.Height),
                Cell = new Rect(cell.X, cell.Y, stop.Cell.Width, stop.Cell.Height)
            };
        }
    }

    private bool TryPlaceNestedCaret(Point point, bool extend)
    {
        var hit = _nestedCaretStops.Where(stop => stop.Cell.Contains(point))
            .OrderBy(stop => stop.Cell.Width * stop.Cell.Height)
            .ThenBy(stop => Math.Abs(point.Y - (stop.Caret.Y + stop.Caret.Height / 2)))
            .ThenBy(stop => Math.Abs(point.X - stop.Caret.X)).FirstOrDefault();
        if (hit is null || ResolveNestedParagraph(hit) is null)
            return false;
        var sameCell = _nestedCaret is { } current && current.Block == hit.Block
            && SameNestedCell(current.Address, hit.Address) && CanSelectNestedParagraphs(current, hit);
        var anchor = _nestedBlockAnchor ?? _nestedCaret;
        if (extend && anchor is not null && SameNestedTable(anchor, hit)
            && !SameNestedCell(anchor.Address, hit.Address))
        {
            _nestedBlockAnchor = anchor;
            _nestedAnchor = hit.Offset;
            _nestedAnchorParagraph = null;
        }
        else if (extend && _nestedBlockAnchor is { } blockAnchor
            && SameNestedCell(blockAnchor.Address, hit.Address) && CanSelectNestedParagraphs(blockAnchor, hit))
        {
            _nestedBlockAnchor = null;
            _nestedAnchor = blockAnchor.Offset;
            _nestedAnchorParagraph = NestedLeaf(blockAnchor.Address).ParagraphIndex;
        }
        else if (extend && sameCell && _nestedCaret is { } previous)
            _nestedAnchorParagraph ??= NestedLeaf(previous.Address).ParagraphIndex;
        else
        {
            _nestedBlockAnchor = null;
            _nestedAnchor = hit.Offset;
            _nestedAnchorParagraph = null;
        }
        _nestedPendingFormat = null;
        _nestedPreferredX = null;
        _nestedCaret = hit;
        _cellCaret = null;
        _cellAnchor = null;
        _hfCaret = null;
        ClearCellBlockSelection();
        _selectionAnchor = _caret;
        InvalidateVisual();
        CaretMoved?.Invoke();
        return true;
    }

    private static bool SameNestedTable(NestedCaretStop first, NestedCaretStop last) =>
        first.Block == last.Block && WithNestedCell(first.Address, 0, 0) == WithNestedCell(last.Address, 0, 0);

    private IEnumerable<(int Row, int Cell)> NestedBlockCells()
    {
        if (_nestedBlockAnchor is not { } anchor || _nestedCaret is not { } active
            || !SameNestedTable(anchor, active) || ResolveNestedTable(anchor) is not { } table)
            yield break;
        var a = NestedLeaf(anchor.Address);
        var b = NestedLeaf(active.Address);
        var first = TableGridProjection.At(table.Rows[a.RowIndex], TableGridProjection.StartColumn(table.Rows[a.RowIndex], a.CellIndex));
        var last = TableGridProjection.At(table.Rows[b.RowIndex], TableGridProjection.StartColumn(table.Rows[b.RowIndex], b.CellIndex));
        if (first is not { } start || last is not { } end)
            yield break;
        for (var row = Math.Min(a.RowIndex, b.RowIndex); row <= Math.Max(a.RowIndex, b.RowIndex); row++)
        {
            foreach (var cell in TableGridProjection.ProjectRow(table.Rows[row]))
            {
                if (cell.StartColumn < Math.Max(start.EndColumnExclusive, end.EndColumnExclusive)
                    && cell.EndColumnExclusive > Math.Min(start.StartColumn, end.StartColumn))
                    yield return (row, cell.CellIndex);
            }
        }
    }

    private Rect? NestedCaretRect()
    {
        if (_nestedCaret is not { } caret || ResolveNestedParagraph(caret) is null)
            return null;
        var stop = FindNestedCaretStop(caret);
        return stop is null ? null : new Rect(stop.Caret.X, stop.Caret.Y, 1.5, stop.Caret.Height);
    }

    private NestedCaretStop? FindNestedCaretStop(NestedCaretStop caret) => _nestedCaretStops
        .Where(item => item.Block == caret.Block && item.Address == caret.Address
            && ReferenceEquals(item.Paragraph, caret.Paragraph) && item.Offset == caret.Offset)
        .OrderBy(item => Math.Abs(item.Caret.Y - caret.Caret.Y))
        .ThenBy(item => Math.Abs(item.Caret.X - caret.Caret.X)).FirstOrDefault();

    private static bool SameNestedCell(TableParagraphAddress left, TableParagraphAddress right) =>
        left.RowIndex == right.RowIndex && left.CellIndex == right.CellIndex
        && left.NestedTableIndex == right.NestedTableIndex
        && (left.NestedParagraph is { } child
            ? right.NestedParagraph is { } other && SameNestedCell(child, other)
            : right.NestedParagraph is null);

    private static TableParagraphAddress NestedLeaf(TableParagraphAddress address) =>
        address.NestedParagraph is { } child ? NestedLeaf(child) : address;

    private static TableParagraphAddress WithNestedParagraph(TableParagraphAddress address, int paragraph) =>
        address.NestedParagraph is { } child
            ? address with { NestedParagraph = WithNestedParagraph(child, paragraph) }
            : address with { ParagraphIndex = paragraph };

    private bool CanSelectNestedParagraphs(NestedCaretStop first, NestedCaretStop last)
    {
        if (first.Block != last.Block || !SameNestedCell(first.Address, last.Address)
            || ResolveNestedTable(first) is not { } table || ResolveNestedParagraph(last) is null)
            return false;
        var leaf = NestedLeaf(first.Address);
        var other = NestedLeaf(last.Address);
        var cell = table.Rows[leaf.RowIndex].Cells[leaf.CellIndex];
        var lo = Math.Min(leaf.ParagraphIndex, other.ParagraphIndex);
        var hi = Math.Max(leaf.ParagraphIndex, other.ParagraphIndex);
        return !cell.NestedTableParagraphOffsets.Any(offset => offset > lo && offset <= hi);
    }

    private IReadOnlyList<(TableParagraphAddress Address, Paragraph Paragraph, int Start, int End)> NestedSelectionRanges()
    {
        if (_nestedBlockAnchor is not null || _nestedCaret is not { } caret || ResolveNestedTable(caret) is not { } table)
            return [];
        var leaf = NestedLeaf(caret.Address);
        var anchorIndex = _nestedAnchorParagraph ?? leaf.ParagraphIndex;
        var cell = table.Rows[leaf.RowIndex].Cells[leaf.CellIndex];
        if (anchorIndex < 0 || anchorIndex >= cell.Paragraphs.Count)
            return [];
        var anchor = (Index: anchorIndex, Offset: _nestedAnchor);
        var focus = (Index: leaf.ParagraphIndex, Offset: caret.Offset);
        var (start, end) = anchor.CompareTo(focus) <= 0 ? (anchor, focus) : (focus, anchor);
        var ranges = new List<(TableParagraphAddress, Paragraph, int, int)>();
        for (var i = start.Index; i <= end.Index; i++)
        {
            var paragraph = cell.Paragraphs[i];
            var length = paragraph.PlainText.Length;
            ranges.Add((WithNestedParagraph(caret.Address, i), paragraph,
                i == start.Index ? Math.Clamp(start.Offset, 0, length) : 0,
                i == end.Index ? Math.Clamp(end.Offset, 0, length) : length));
        }
        return ranges;
    }

    private bool HasNestedSelection() => _nestedBlockAnchor is null && NestedSelectionRanges() is { Count: > 0 } ranges
        && (ranges.Count > 1 || ranges[0].Start != ranges[0].End);

    private void SelectAllNestedText(NestedCaretStop caret)
    {
        if (ResolveNestedTable(caret) is not { } table) return;
        var leaf = NestedLeaf(caret.Address);
        var cell = table.Rows[leaf.RowIndex].Cells[leaf.CellIndex];
        var first = leaf.ParagraphIndex;
        var last = first;
        while (first > 0 && !cell.NestedTableParagraphOffsets.Contains(first)) first--;
        while (last + 1 < cell.Paragraphs.Count && !cell.NestedTableParagraphOffsets.Contains(last + 1)) last++;
        _nestedAnchorParagraph = first;
        _nestedAnchor = 0;
        _nestedCaret = caret with { Address = WithNestedParagraph(caret.Address, last),
            Paragraph = cell.Paragraphs[last], Offset = cell.Paragraphs[last].PlainText.Length };
        _nestedPendingFormat = null;
        InvalidateVisual();
        CaretMoved?.Invoke();
    }

    private static TableParagraphAddress WithNestedCell(TableParagraphAddress address, int row, int cell) =>
        address.NestedParagraph is { } child
            ? address with { NestedParagraph = WithNestedCell(child, row, cell) }
            : new TableParagraphAddress(row, cell, 0);

    private Table? ResolveNestedTable(NestedCaretStop caret)
    {
        if (ResolveNestedParagraph(caret) is null || _doc.Blocks[caret.Block] is not Table table)
            return null;
        var address = caret.Address;
        while (address.NestedParagraph is { } child && address.NestedTableIndex is { } nested)
        {
            table = table.Rows[address.RowIndex].Cells[address.CellIndex].NestedTables[nested];
            address = child;
        }
        return table;
    }

    private void NavigateNestedTab(NestedCaretStop caret, Paragraph paragraph, bool forward)
    {
        if (ResolveNestedTable(caret) is not { } table)
            return;
        var leaf = caret.Address;
        while (leaf.NestedParagraph is { } child) leaf = child;
        var cells = table.Rows.SelectMany((row, rowIndex) => TableGridProjection.ProjectRow(row)
            .Where(item => item.Cell.VerticalMerge != VerticalMergeState.Continue && item.Cell.Paragraphs.Count > 0)
            .Select(item => (Row: rowIndex, Cell: item.CellIndex))).ToList();
        var current = cells.IndexOf((leaf.RowIndex, leaf.CellIndex));
        if (current < 0)
            return;
        var next = current + (forward ? 1 : -1);
        if (next == cells.Count && forward && IsEditableCellParagraph(paragraph))
        {
            MutationBus.Execute(new AppendNestedTableRowCommand(caret.Block, caret.Address));
            cells = table.Rows.SelectMany((row, rowIndex) => TableGridProjection.ProjectRow(row)
                .Where(item => item.Cell.VerticalMerge != VerticalMergeState.Continue && item.Cell.Paragraphs.Count > 0)
                .Select(item => (Row: rowIndex, Cell: item.CellIndex))).ToList();
        }
        if (next < 0 || next >= cells.Count)
            return;
        var target = cells[next];
        var targetParagraph = table.Rows[target.Row].Cells[target.Cell].Paragraphs[0];
        var address = WithNestedCell(caret.Address, target.Row, target.Cell);
        _nestedCaret = _nestedCaretStops.FirstOrDefault(stop => stop.Block == caret.Block
            && stop.Address == address && stop.Offset == 0 && ReferenceEquals(stop.Paragraph, targetParagraph))
            ?? caret with { Address = address, Paragraph = targetParagraph, Offset = 0 };
        _nestedAnchor = 0;
        _nestedPendingFormat = null;
        InvalidateLayoutAndVisual();
        CaretMoved?.Invoke();
    }

    private void MoveNestedVertically(NestedCaretStop caret, int direction, bool extend)
    {
        if (FindNestedCaretStop(caret) is not { } current)
            return;
        _nestedPreferredX ??= current.Caret.X;
        var candidates = _nestedCaretStops.Where(stop => stop.Block == current.Block
            && SameNestedCell(stop.Address, current.Address)
            && (direction < 0 ? stop.Caret.Y < current.Caret.Y : stop.Caret.Y > current.Caret.Y));
        var target = candidates.OrderBy(stop => Math.Abs(stop.Caret.Y - current.Caret.Y))
            .ThenBy(stop => Math.Abs(stop.Caret.X - _nestedPreferredX.Value)).FirstOrDefault();
        if (target is null)
        {
            // Follow the logical column through vertical merges rather than landing in
            // an empty continuation cell or drifting into a neighboring column.
            if (ResolveNestedTable(current) is not { } table)
                return;
            var leaf = NestedLeaf(current.Address);
            var start = TableGridProjection.StartColumn(table.Rows[leaf.RowIndex], leaf.CellIndex);
            var span = TableGridProjection.NormalizeSpan(table.Rows[leaf.RowIndex].Cells[leaf.CellIndex].GridSpan);
            var x = _nestedPreferredX.Value;
            var fraction = current.Cell.Width > 0 ? (x - current.Cell.Left) / current.Cell.Width : 0;
            var column = start + Math.Clamp((int)(fraction * span), 0, span - 1);
            for (var row = leaf.RowIndex + direction; row >= 0 && row < table.Rows.Count; row += direction)
            {
                var projected = TableGridProjection.At(table.Rows[row], column);
                if (projected is not { } cell || cell.Cell.VerticalMerge == VerticalMergeState.Continue)
                    continue;
                target = _nestedCaretStops.Where(stop => SameNestedTable(current, stop)
                        && NestedLeaf(stop.Address).RowIndex == row && NestedLeaf(stop.Address).CellIndex == cell.CellIndex)
                    .OrderBy(stop => Math.Abs(stop.Caret.Y - current.Caret.Y))
                    .ThenBy(stop => Math.Abs(stop.Caret.X - x)).FirstOrDefault();
                if (target is not null)
                    break;
            }
        }
        if (target is null)
            return;
        var anchor = _nestedBlockAnchor ?? current;
        if (extend && SameNestedTable(anchor, target) && !SameNestedCell(anchor.Address, target.Address))
        {
            MoveNestedTo(target, false);
            _nestedBlockAnchor = anchor;
            _nestedAnchor = target.Offset;
            _nestedAnchorParagraph = null;
        }
        else if (extend && _nestedBlockAnchor is { } blockAnchor
            && SameNestedCell(blockAnchor.Address, target.Address) && CanSelectNestedParagraphs(blockAnchor, target))
        {
            MoveNestedTo(target, false);
            _nestedAnchor = blockAnchor.Offset;
            _nestedAnchorParagraph = NestedLeaf(blockAnchor.Address).ParagraphIndex;
        }
        else
        {
            if (extend && !CanSelectNestedParagraphs(current, target))
                return;
            MoveNestedTo(target, extend);
        }
        _nestedPendingFormat = null;
        CaretMoved?.Invoke();
    }

    private void MoveNestedTo(NestedCaretStop target, bool extend)
    {
        ClearEquationSelection();
        target = target with { Offset = SnapEquationCaretOffset(target.Paragraph, target.Offset,
            _nestedCaret is { } currentCaret && target.Offset < currentCaret.Offset) };
        _nestedBlockAnchor = null;
        if (extend && _nestedCaret is { } current)
            _nestedAnchorParagraph ??= NestedLeaf(current.Address).ParagraphIndex;
        else
        {
            _nestedAnchor = target.Offset;
            _nestedAnchorParagraph = null;
        }
        _nestedCaret = target;
    }

    private NestedCaretStop? AdjacentNestedParagraph(NestedCaretStop caret, int direction)
    {
        if (ResolveNestedTable(caret) is not { } table) return null;
        var leaf = NestedLeaf(caret.Address);
        var cell = table.Rows[leaf.RowIndex].Cells[leaf.CellIndex];
        var index = leaf.ParagraphIndex + direction;
        if (index < 0 || index >= cell.Paragraphs.Count) return null;
        var paragraph = cell.Paragraphs[index];
        var target = caret with { Address = WithNestedParagraph(caret.Address, index), Paragraph = paragraph,
            Offset = direction < 0 ? paragraph.PlainText.Length : 0 };
        return CanSelectNestedParagraphs(caret, target) ? target : null;
    }

    private void ClampNestedCaret()
    {
        if (_nestedCaret is not { } caret)
            return;
        if (ResolveNestedParagraph(caret) is not { } paragraph)
        {
            // Structural edits can move the same paragraph to another nested table.
            var moved = FindNestedParagraphAddress(caret.Block, caret.Paragraph);
            if (moved is null)
            {
                _nestedCaret = null;
                return;
            }
            caret = caret with { Address = moved };
            paragraph = caret.Paragraph;
        }
        _nestedCaret = caret with { Offset = Math.Clamp(caret.Offset, 0, paragraph.PlainText.Length) };
        if (ResolveNestedTable(caret) is { } table && _nestedAnchorParagraph is { } index)
        {
            var leaf = NestedLeaf(caret.Address);
            var paragraphs = table.Rows[leaf.RowIndex].Cells[leaf.CellIndex].Paragraphs;
            if (index >= 0 && index < paragraphs.Count)
                _nestedAnchor = Math.Clamp(_nestedAnchor, 0, paragraphs[index].PlainText.Length);
            else { _nestedAnchorParagraph = null; _nestedAnchor = _nestedCaret.Offset; }
        }
        else _nestedAnchor = Math.Clamp(_nestedAnchor, 0, paragraph.PlainText.Length);
    }

    private TableParagraphAddress? FindNestedParagraphAddress(int block, Paragraph paragraph)
    {
        if (block < 0 || block >= _doc.Blocks.Count || _doc.Blocks[block] is not Table root)
            return null;
        var path = new List<NestedCellStep>();
        return Find(root);

        TableParagraphAddress? Find(Table table)
        {
            for (var r = 0; r < table.Rows.Count; r++)
                for (var c = 0; c < table.Rows[r].Cells.Count; c++)
                {
                    var cell = table.Rows[r].Cells[c];
                    if (path.Count > 0)
                    {
                        var p = cell.Paragraphs.FindIndex(item => ReferenceEquals(item, paragraph));
                        if (p >= 0) return NestedParagraphAddress(path, r, c, p);
                    }
                    if (path.Count >= 32) continue;
                    for (var n = 0; n < cell.NestedTables.Count; n++)
                    {
                        path.Add(new NestedCellStep(r, c, n));
                        var found = Find(cell.NestedTables[n]);
                        path.RemoveAt(path.Count - 1);
                        if (found is not null) return found;
                    }
                }
            return null;
        }
    }

    private string NestedSelectedText()
    {
        if (_nestedBlockAnchor is not null && _nestedCaret is { } active && ResolveNestedTable(active) is { } table)
            return string.Join("\n", NestedBlockCells().GroupBy(c => c.Row).Select(row =>
                string.Join("\t", row.Where(c => table.Rows[c.Row].Cells[c.Cell].VerticalMerge != VerticalMergeState.Continue)
                    .Select(c => table.Rows[c.Row].Cells[c.Cell].PlainText))));
        return string.Join("\n", NestedSelectionRanges().Select(range => range.Paragraph.PlainText[range.Start..range.End]));
    }

    private IEnumerable<Paragraph> NestedBlockParagraphs()
    {
        if (_nestedCaret is not { } active || ResolveNestedTable(active) is not { } table)
            yield break;
        foreach (var target in NestedBlockCells())
            foreach (var paragraph in table.Rows[target.Row].Cells[target.Cell].Paragraphs)
                yield return paragraph;
    }

    private IReadOnlyList<(TableParagraphAddress Address, Paragraph Paragraph, int Start, int End)> NestedFormattingRanges()
    {
        if (_nestedBlockAnchor is null)
            return NestedSelectionRanges();
        if (_nestedCaret is not { } active || ResolveNestedTable(active) is not { } table)
            return [];
        var ranges = new List<(TableParagraphAddress, Paragraph, int, int)>();
        foreach (var cell in NestedBlockCells())
        {
            var paragraphs = table.Rows[cell.Row].Cells[cell.Cell].Paragraphs;
            for (var index = 0; index < paragraphs.Count; index++)
                ranges.Add((WithNestedParagraph(WithNestedCell(active.Address, cell.Row, cell.Cell), index),
                    paragraphs[index], 0, paragraphs[index].PlainText.Length));
        }
        return ranges;
    }

    private bool CanClearNestedCell(TableCell cell) =>
        cell.Paragraphs.Count > 0 && cell.Paragraphs.All(p => IsEditableCellParagraph(p) && IsNestedTextParagraph(p))
        && cell.NestedTables.All(t => t.Rows.All(r => r.Cells.All(CanClearNestedCell)));

    private bool ReplaceNestedBlock(string text)
    {
        if (_nestedBlockAnchor is null || _nestedCaret is not { } active)
            return false;
        if (IsEditingLocked || text.Contains('\r') || text.Contains('\n') || ResolveNestedTable(active) is not { } table)
            return true;
        var targets = NestedBlockCells()
            .Where(c => table.Rows[c.Row].Cells[c.Cell].VerticalMerge != VerticalMergeState.Continue)
            .Select(c => (Address: WithNestedCell(active.Address, c.Row, c.Cell), Cell: table.Rows[c.Row].Cells[c.Cell]))
            .ToArray();
        if (targets.Length == 0 || targets.Any(t => !CanClearNestedCell(t.Cell)
                || (TrackChangesEnabled && t.Cell.NestedTables.Count > 0)))
            return true;

        var ownsGroup = !_bus.IsUndoGroupOpen;
        if (ownsGroup) MutationBus.BeginUndoGroup();
        try
        {
            foreach (var target in targets)
            {
                if (TrackChangesEnabled)
                {
                    for (var i = 0; i < target.Cell.Paragraphs.Count; i++)
                    {
                        var index = i;
                        var paragraph = target.Cell.Paragraphs[index];
                        if (paragraph.PlainText.Length == 0) continue;
                        MutationBus.Execute(new ReplaceTableCellParagraphRunsCommand(active.Block,
                            WithNestedParagraph(target.Address, index), p =>
                            {
                                var clone = DocumentModelCloner.CloneParagraph(p, RevisionClonePolicy.Preserve);
                                p.Runs.Clear();
                                p.Runs.AddRange(clone.Runs);
                                RevisionEditPlanner.DeleteRangeAsRevision(p, 0, p.PlainText.Length,
                                    RevisionAuthor, _editingSession.RevisionDateXmlForEdit());
                            }));
                    }
                }
                else
                {
                    var source = target.Cell.Paragraphs[0];
                    MutationBus.Execute(new ClearTableCellContentsCommand(active.Block, target.Address,
                        new Paragraph { Formatting = source.Formatting, StyleId = source.StyleId }));
                }
            }
            var first = targets[0];
            _nestedBlockAnchor = null;
            _nestedCaret = active with { Address = first.Address, Paragraph = first.Cell.Paragraphs[0], Offset = 0 };
            _nestedAnchor = 0;
            _nestedAnchorParagraph = null;
            _nestedPendingFormat = null;
            if (text.Length > 0)
                EditNestedText(text);
            if (ownsGroup) MutationBus.CommitUndoGroup("Replace table block");
        }
        catch
        {
            if (ownsGroup && _bus.IsUndoGroupOpen) MutationBus.RollbackUndoGroup();
            _nestedCaret = null;
            _nestedBlockAnchor = null;
            throw;
        }
        InvalidateLayoutAndVisual();
        CaretMoved?.Invoke();
        return true;
    }

    private void DrawNestedSelection(DrawingContext context)
    {
        if (_nestedBlockAnchor is not null && _nestedCaret is { } active)
        {
            var cells = NestedBlockCells().Select(c => WithNestedCell(active.Address, c.Row, c.Cell)).ToHashSet();
            foreach (var rect in _nestedCaretStops.Where(s => s.Block == active.Block
                && cells.Contains(WithNestedCell(s.Address, NestedLeaf(s.Address).RowIndex, NestedLeaf(s.Address).CellIndex)))
                .Select(s => s.Cell).Distinct())
                context.FillRectangle(SelectionBrush, rect);
            return;
        }
        if (!HasNestedSelection())
            return;
        var ranges = NestedSelectionRanges();
        foreach (var visual in _nestedBidiVisuals)
        {
            var range = ranges.FirstOrDefault(range => ReferenceEquals(range.Paragraph, visual.Paragraph));
            if (range.Paragraph is null)
                continue;
            foreach (var element in visual.Line.Elements)
            {
                var start = visual.StartOffset + element.Start;
                if (start < range.End && start + element.Length > range.Start)
                    context.FillRectangle(SelectionBrush,
                        new Rect(visual.X + element.X, visual.Y, element.Width, visual.Height));
            }
        }
        for (var index = 0; index + 1 < _nestedCaretStops.Count; index++)
        {
            var stop = _nestedCaretStops[index];
            var next = _nestedCaretStops[index + 1];
            if (!stop.Bidi && ranges.Any(range => ReferenceEquals(stop.Paragraph, range.Paragraph)
                    && stop.Offset >= range.Start && stop.Offset < range.End)
                && ReferenceEquals(next.Paragraph, stop.Paragraph)
                && next.Offset == DocumentTextElements.Next(stop.Paragraph.PlainText, stop.Offset)
                && next.Caret.Y == stop.Caret.Y)
                context.FillRectangle(SelectionBrush, new Rect(Math.Min(stop.Caret.X, next.Caret.X), stop.Caret.Y,
                    Math.Max(1, Math.Abs(next.Caret.X - stop.Caret.X)), stop.Caret.Height));
        }
    }

    private bool TryMoveNestedBidiCaret(NestedCaretStop caret, int delta, bool extend, out int logicalDelta)
    {
        logicalDelta = delta;
        if (delta is not (-1 or 1) || FindNestedCaretStop(caret) is not { Bidi: true } current)
            return false;
        var target = _nestedCaretStops.Where(stop => stop.Bidi && stop.Block == current.Block
            && stop.Address == current.Address && Math.Abs(stop.Caret.Y - current.Caret.Y) < 0.5
            && (delta < 0 ? stop.Caret.X < current.Caret.X - 0.1 : stop.Caret.X > current.Caret.X + 0.1))
            .OrderBy(stop => Math.Abs(stop.Caret.X - current.Caret.X)).FirstOrDefault();
        if (target is null)
        {
            if (ResolveParagraphFmt(caret.Paragraph).Rtl)
                logicalDelta = -delta;
            return false;
        }
        MoveNestedTo(target, extend);
        InvalidateVisual();
        CaretMoved?.Invoke();
        return true;
    }

    private bool EditNestedText(string text, bool backward = false, bool delete = false)
    {
        _nestedPreferredX = null;
        if (_nestedCaret is not { } caret)
            return false;
        if (_nestedBlockAnchor is not null)
            return ReplaceNestedBlock(text);
        if (NestedSelectionRanges() is { Count: > 1 } ranges)
            return ReplaceNestedParagraphSelection(ranges, text);
        var paragraph = ResolveNestedParagraph(caret);
        if (paragraph is null || !IsEditableCellParagraph(paragraph) || !IsNestedTextParagraph(paragraph)
            || text.Contains('\r') || (text.Contains('\n') && text != "\n"))
            return true;
        var length = paragraph.PlainText.Length;
        var end = Math.Clamp(caret.Offset, 0, length);
        var anchor = Math.Clamp(_nestedAnchor, 0, length);
        var start = Math.Min(end, anchor);
        var count = Math.Abs(end - anchor);
        if (delete && count == 0)
        {
            start = backward ? DocumentTextElements.Previous(paragraph.PlainText, end) : end;
            count = backward ? end - start : DocumentTextElements.Next(paragraph.PlainText, end) - end;
        }
        var snappedStart = SnapEquationCaretOffset(paragraph, start, backward: true);
        var snappedEnd = SnapEquationCaretOffset(paragraph, start + count, backward: false);
        start = snappedStart;
        count = snappedEnd - start;
        if (count == 0 && text.Length == 0)
            return true;

        var next = start;
        var fmt = _nestedPendingFormat ?? ActiveFormatting(paragraph, start);
        MutationBus.Execute(new ReplaceTableCellParagraphRunsCommand(caret.Block, caret.Address, p =>
        {
            // The command retains the original runs for undo; edit a deep copy instead.
            var clone = DocumentModelCloner.CloneParagraph(p, RevisionClonePolicy.Preserve);
            p.Runs.Clear();
            p.Runs.AddRange(clone.Runs);
            if (count > 0 && p.Runs.Any(run => run.Equation is not null))
            {
                var cells = ParaCells(p);
                if (TrackChangesEnabled)
                {
                    var (marked, caretOffset) = MarkCellsDeleted(cells, start, start + count);
                    SetRuns(p, marked);
                    next = RevisionEditPlanner.InsertText(p, caretOffset, text, fmt,
                        new(RevisionKind.Inserted, RevisionAuthor, _editingSession.RevisionDateXmlForEdit()));
                }
                else
                {
                    cells.RemoveRange(start, count);
                    SetRuns(p, cells);
                    next = RevisionEditPlanner.InsertText(p, start, text, fmt);
                }
                return;
            }
            if (TrackChangesEnabled)
            {
                if (count > 0)
                    next = RevisionEditPlanner.DeleteRangeAsRevision(p, start, start + count,
                        RevisionAuthor, _editingSession.RevisionDateXmlForEdit()).CaretOffset;
                next = RevisionEditPlanner.InsertText(p, next, text, fmt,
                    new(RevisionKind.Inserted, RevisionAuthor, _editingSession.RevisionDateXmlForEdit()));
            }
            else if (count > 0)
            {
                if (RevisionEditPlanner.TryReplacePlainTextRange(p, start, count, text))
                    next = start + text.Length;
            }
            else
                next = RevisionEditPlanner.InsertText(p, start, text, fmt);
        }));
        _nestedCaret = caret with { Offset = next };
        _nestedAnchor = next;
        _nestedAnchorParagraph = null;
        InvalidateLayoutAndVisual();
        CaretMoved?.Invoke();
        return true;
    }

    private bool ReplaceNestedParagraphSelection(
        IReadOnlyList<(TableParagraphAddress Address, Paragraph Paragraph, int Start, int End)> ranges, string text)
    {
        if (_nestedCaret is not { } caret || ResolveNestedTable(caret) is not { } table
            || text.Contains('\r') || text.Contains('\n')
            || ranges.Any(range => !IsEditableCellParagraph(range.Paragraph) || !IsNestedTextParagraph(range.Paragraph)
                || (!TrackChangesEnabled && range.End > range.Start
                    && !RevisionEditPlanner.CanReplacePlainTextRange(range.Paragraph, range.Start, range.End - range.Start)))
            || (TrackChangesEnabled && ranges.Take(ranges.Count - 1).Any(range =>
                range.Paragraph.MarkRevision != RevisionKind.None &&
                !(range.Paragraph.MarkRevision == RevisionKind.Inserted && range.Paragraph.MarkRevisionAuthor == RevisionAuthor))))
            return true;
        var first = ranges[0];
        var leaf = NestedLeaf(first.Address);
        var cell = table.Rows[leaf.RowIndex].Cells[leaf.CellIndex];
        var format = _nestedPendingFormat ?? ActiveFormatting(first.Paragraph, first.Start);
        var ownsGroup = !_bus.IsUndoGroupOpen;
        if (ownsGroup) MutationBus.BeginUndoGroup();
        try
        {
            foreach (var range in ranges)
            {
                if (range.End <= range.Start) continue;
                MutationBus.Execute(new ReplaceTableCellParagraphRunsCommand(caret.Block, range.Address, p =>
                {
                    var clone = DocumentModelCloner.CloneParagraph(p, RevisionClonePolicy.Preserve);
                    p.Runs.Clear();
                    p.Runs.AddRange(clone.Runs);
                    if (TrackChangesEnabled)
                        RevisionEditPlanner.DeleteRangeAsRevision(p, range.Start, range.End,
                            RevisionAuthor, _editingSession.RevisionDateXmlForEdit());
                    else
                        RevisionEditPlanner.TryReplacePlainTextRange(p, range.Start, range.End - range.Start, string.Empty);
                }));
            }
            var mergeIndex = leaf.ParagraphIndex;
            for (var i = 0; i < ranges.Count - 1; i++)
            {
                var command = new MergeTableCellParagraphsCommand(caret.Block, WithNestedParagraph(first.Address, mergeIndex),
                    TrackChangesEnabled ? RevisionAuthor : null,
                    TrackChangesEnabled ? _editingSession.RevisionDateXmlForEdit() : null);
                var before = cell.Paragraphs.Count;
                MutationBus.Execute(command);
                if (command.ResultParagraph is null)
                    throw new InvalidOperationException("Unable to remove the nested paragraph boundary.");
                if (cell.Paragraphs.Count == before) mergeIndex++;
            }
            var paragraph = cell.Paragraphs[leaf.ParagraphIndex];
            var offset = Math.Min(first.Start, paragraph.PlainText.Length);
            _nestedCaret = caret with { Address = first.Address, Paragraph = paragraph, Offset = offset };
            _nestedAnchor = offset;
            _nestedAnchorParagraph = null;
            _nestedPendingFormat = format;
            if (text.Length > 0) EditNestedText(text);
            if (ownsGroup) MutationBus.CommitUndoGroup("Replace table selection");
        }
        catch
        {
            if (ownsGroup) MutationBus.RollbackUndoGroup();
            _nestedCaret = null;
            _nestedAnchorParagraph = null;
            throw;
        }
        InvalidateLayoutAndVisual();
        CaretMoved?.Invoke();
        return true;
    }

    private bool ApplyNestedFormatting(Func<RunFormatting, RunFormatting> transform, bool clearStyle = false)
    {
        if (_nestedCaret is not { } caret)
            return false;
        if (ResolveNestedParagraph(caret) is not { } paragraph || !IsEditableCellParagraph(paragraph) || !IsNestedTextParagraph(paragraph))
            return true;
        var ranges = NestedFormattingRanges();
        if (ranges.Count > 1 || _nestedBlockAnchor is not null)
        {
            if (ranges.Any(range => !IsEditableCellParagraph(range.Paragraph) || !IsNestedTextParagraph(range.Paragraph))) return true;
            var ownsGroup = !_bus.IsUndoGroupOpen;
            if (ownsGroup) MutationBus.BeginUndoGroup();
            try
            {
                foreach (var range in ranges.Where(range => range.End > range.Start
                    && (!clearStyle || NeedsClearRunFormatting(range.Paragraph, range.Start, range.End))))
                    MutationBus.Execute(new ReplaceTableCellParagraphRunsCommand(caret.Block, range.Address, p =>
                    {
                        var clone = DocumentModelCloner.CloneParagraph(p, RevisionClonePolicy.Preserve);
                        p.Runs.Clear();
                        p.Runs.AddRange(clone.Runs);
                        RevisionEditPlanner.ApplyFormattingRange(p, range.Start, range.End, transform,
                            TrackChangesEnabled ? _doc : null, TrackChangesEnabled ? RevisionAuthor : null,
                            TrackChangesEnabled ? _editingSession.RevisionDateXmlForEdit() : null, clearStyle: clearStyle,
                            forceTracking: TrackChangesEnabled);
                    }));
                if (ownsGroup) MutationBus.CommitUndoGroup("Format table selection");
            }
            catch { if (ownsGroup) MutationBus.RollbackUndoGroup(); throw; }
            InvalidateLayoutAndVisual();
            return true;
        }
        var start = Math.Min(_nestedAnchor, caret.Offset);
        var end = Math.Max(_nestedAnchor, caret.Offset);
        if (start == end && clearStyle)
        {
            start = 0;
            end = paragraph.PlainText.Length;
            if (end == 0) return true;
        }
        else if (start == end)
        {
            _nestedPendingFormat = transform(_nestedPendingFormat ?? ActiveFormatting(paragraph, start));
            return true;
        }
        if (clearStyle && !NeedsClearRunFormatting(paragraph, start, end)) return true;
        MutationBus.Execute(new ReplaceTableCellParagraphRunsCommand(caret.Block, caret.Address, p =>
        {
            var clone = DocumentModelCloner.CloneParagraph(p, RevisionClonePolicy.Preserve);
            p.Runs.Clear();
            p.Runs.AddRange(clone.Runs);
            RevisionEditPlanner.ApplyFormattingRange(p, start, end, transform,
                TrackChangesEnabled ? _doc : null, TrackChangesEnabled ? RevisionAuthor : null,
                TrackChangesEnabled ? _editingSession.RevisionDateXmlForEdit() : null, clearStyle: clearStyle,
                forceTracking: TrackChangesEnabled);
        }));
        InvalidateLayoutAndVisual();
        return true;
    }

    private static TableParagraphAddress NextNestedParagraph(TableParagraphAddress address) =>
        address.NestedParagraph is { } child
            ? address with { NestedParagraph = NextNestedParagraph(child) }
            : address with { ParagraphIndex = address.ParagraphIndex + 1 };

    private static TableParagraphAddress PreviousNestedParagraph(TableParagraphAddress address) =>
        address.NestedParagraph is { } child
            ? address with { NestedParagraph = PreviousNestedParagraph(child) }
            : address with { ParagraphIndex = address.ParagraphIndex - 1 };

    private bool MergeNestedAtBoundary(NestedCaretStop caret, Paragraph paragraph, bool backward)
    {
        if (_nestedAnchor != caret.Offset || (backward ? caret.Offset != 0 : caret.Offset != paragraph.PlainText.Length))
            return false;
        var leaf = caret.Address;
        while (leaf.NestedParagraph is { } child) leaf = child;
        if (ResolveNestedTable(caret) is not { } table)
            return true;
        var cell = table.Rows[leaf.RowIndex].Cells[leaf.CellIndex];
        var firstIndex = leaf.ParagraphIndex - (backward ? 1 : 0);
        if (firstIndex < 0 || firstIndex + 1 >= cell.Paragraphs.Count
            || !IsEditableCellParagraph(cell.Paragraphs[firstIndex]) || !IsEditableCellParagraph(cell.Paragraphs[firstIndex + 1]))
            return true;
        var firstAddress = backward ? PreviousNestedParagraph(caret.Address) : caret.Address;
        var offset = cell.Paragraphs[firstIndex].PlainText.Length;
        var command = new MergeTableCellParagraphsCommand(caret.Block, firstAddress,
            TrackChangesEnabled ? RevisionAuthor : null,
            TrackChangesEnabled ? _editingSession.RevisionDateXmlForEdit() : null);
        MutationBus.Execute(command);
        if (command.ResultParagraph is not { } merged)
            return true;
        _nestedCaret = caret with { Address = firstAddress, Paragraph = merged, Offset = offset };
        _nestedAnchor = offset;
        _nestedPendingFormat = null;
        InvalidateLayoutAndVisual();
        CaretMoved?.Invoke();
        return true;
    }

    private bool SplitNestedParagraph(NestedCaretStop caret, Paragraph paragraph)
    {
        if (_nestedBlockAnchor is not null)
            return true;
        if (NestedSelectionRanges() is { Count: > 1 })
        {
            var ownsGroup = !_bus.IsUndoGroupOpen;
            if (ownsGroup) MutationBus.BeginUndoGroup();
            try
            {
                EditNestedText(string.Empty, delete: true);
                var result = !HasNestedSelection() && _nestedCaret is { } current
                    && ResolveNestedParagraph(current) is { } p && SplitNestedParagraph(current, p);
                if (ownsGroup) MutationBus.CommitUndoGroup("Insert paragraph");
                return result;
            }
            catch { if (ownsGroup) MutationBus.RollbackUndoGroup(); throw; }
        }
        if (!IsEditableCellParagraph(paragraph) || !IsNestedTextParagraph(paragraph))
            return false;
        var start = Math.Min(_nestedAnchor, caret.Offset);
        var count = Math.Abs(_nestedAnchor - caret.Offset);
        if (count > 0 && !RevisionEditPlanner.CanReplacePlainTextRange(paragraph, start, count))
            return false;
        var command = new SplitTableCellParagraphCommand(caret.Block, caret.Address, _nestedAnchor, caret.Offset,
            TrackChangesEnabled ? RevisionAuthor : null,
            TrackChangesEnabled ? _editingSession.RevisionDateXmlForEdit() : null);
        MutationBus.Execute(command);
        if (command.SecondParagraph is not { } second)
            return false;
        _nestedCaret = caret with { Address = NextNestedParagraph(caret.Address), Paragraph = second, Offset = 0 };
        _nestedAnchor = 0;
        _nestedAnchorParagraph = null;
        _nestedPendingFormat = null;
        InvalidateLayoutAndVisual();
        CaretMoved?.Invoke();
        return true;
    }

    private bool PasteNestedDocument(TextDocument source)
    {
        if (_nestedCaret is not { } original || IsEditingLocked
            || source is null || source.Blocks.Count == 0 || source.Blocks.Any(b => b is not Paragraph and not Table)
            || ResolveNestedParagraph(original) is not { } paragraph
            || !IsEditableCellParagraph(paragraph) || !IsNestedTextParagraph(paragraph))
            return false;

        var anchor = _nestedAnchor;
        var anchorParagraph = _nestedAnchorParagraph;
        var blockAnchor = _nestedBlockAnchor;
        var ownsGroup = !_bus.IsUndoGroupOpen;
        if (ownsGroup) MutationBus.BeginUndoGroup();
        try
        {
            if (blockAnchor is not null)
                ReplaceNestedBlock(string.Empty);
            else if (HasNestedSelection())
                EditNestedText(string.Empty, delete: true);
            if (_nestedBlockAnchor is not null || HasNestedSelection()
                || _nestedCaret is not { } caret || ResolveNestedParagraph(caret) is not { } destination
                || !IsEditableCellParagraph(destination) || !IsNestedTextParagraph(destination))
            {
                if (ownsGroup) MutationBus.RollbackUndoGroup();
                _nestedCaret = original;
                _nestedAnchor = anchor;
                _nestedAnchorParagraph = anchorParagraph;
                _nestedBlockAnchor = blockAnchor;
                return false;
            }

            var blocks = DocumentMerge.CloneBlocksForInsertion(_doc, source);
            if (TrackChangesEnabled)
                foreach (var block in blocks) MarkPastedBlockAsInserted(block);
            var command = new PasteTableCellBlocksCommand(caret.Block, caret.Address, caret.Offset, blocks,
                TrackChangesEnabled ? RevisionAuthor : null,
                TrackChangesEnabled ? _editingSession.RevisionDateXmlForEdit() : null);
            MutationBus.Execute(command);
            var address = WithNestedParagraph(caret.Address, command.ResultParagraphIndex);
            if (!RecursiveTableCellAddress.TryGetCell(_doc, caret.Block, address, out _, out var cell, out var index))
                throw new InvalidOperationException("The pasted cell paragraph could not be resolved.");
            _nestedCaret = caret with { Address = address, Paragraph = cell.Paragraphs[index], Offset = command.ResultOffset };
            _nestedAnchor = command.ResultOffset;
            _nestedAnchorParagraph = null;
            _nestedPendingFormat = null;
            if (ownsGroup) MutationBus.CommitUndoGroup("Paste");
        }
        catch
        {
            if (ownsGroup && _bus.IsUndoGroupOpen) MutationBus.RollbackUndoGroup();
            _nestedCaret = original;
            _nestedAnchor = anchor;
            _nestedAnchorParagraph = anchorParagraph;
            _nestedBlockAnchor = blockAnchor;
            throw;
        }
        InvalidateLayoutAndVisual();
        CaretMoved?.Invoke();
        Focus();
        return true;
    }

    private void MarkPastedBlockAsInserted(Block block)
    {
        if (block is Table table)
        {
            foreach (var cell in table.Rows.SelectMany(row => row.Cells))
            {
                foreach (var paragraph in cell.Paragraphs) MarkPastedBlockAsInserted(paragraph);
                foreach (var nested in cell.NestedTables) MarkPastedBlockAsInserted(nested);
            }
        }
        else if (block is Paragraph paragraph)
        {
            foreach (var run in paragraph.Runs.Where(r => r.Revision == RevisionKind.None))
            {
                run.Revision = RevisionKind.Inserted;
                run.RevisionAuthor = RevisionAuthor;
                run.RevisionDateXml = _editingSession.RevisionDateXmlForEdit();
            }
        }
    }

    private bool PasteNestedLines(IReadOnlyList<string> lines, string undoLabel)
    {
        if (_nestedCaret is not { } original || ResolveNestedParagraph(original) is not { } paragraph
            || !IsEditableCellParagraph(paragraph) || !IsNestedTextParagraph(paragraph))
            return false;
        var anchor = _nestedAnchor;
        var anchorParagraph = _nestedAnchorParagraph;
        var start = Math.Min(anchor, original.Offset);
        var count = Math.Abs(anchor - original.Offset);
        if (NestedSelectionRanges().Count <= 1 && !TrackChangesEnabled && count > 0 && !RevisionEditPlanner.CanReplacePlainTextRange(paragraph, start, count))
            return false;
        var format = _nestedPendingFormat ?? ActiveFormatting(paragraph, start);
        var ownsGroup = !_bus.IsUndoGroupOpen;
        if (ownsGroup) MutationBus.BeginUndoGroup();
        try
        {
            EditNestedText(lines[0]);
            for (var index = 1; index < lines.Count; index++)
            {
                if (_nestedCaret is not { } caret || ResolveNestedParagraph(caret) is not { } current
                    || !SplitNestedParagraph(caret, current))
                    throw new InvalidOperationException("Unable to split the nested cell for paste.");
                _nestedPendingFormat = format;
                if (lines[index].Length > 0) EditNestedText(lines[index]);
            }
            if (ownsGroup) MutationBus.CommitUndoGroup(undoLabel);
        }
        catch
        {
            if (ownsGroup)
            {
                MutationBus.RollbackUndoGroup();
                _nestedCaret = original;
                _nestedAnchor = anchor;
                _nestedAnchorParagraph = anchorParagraph;
                InvalidateLayoutAndVisual();
            }
            throw;
        }
        Focus();
        return true;
    }

    private bool ToggleNestedFormatting(Func<RunFormatting, bool> get, Func<RunFormatting, bool, RunFormatting> set)
    {
        if (_nestedCaret is not { } caret)
            return false;
        if (ResolveNestedParagraph(caret) is not { } paragraph)
            return true;
        var start = Math.Min(_nestedAnchor, caret.Offset);
        var end = Math.Max(_nestedAnchor, caret.Offset);
        var allSet = get(_nestedPendingFormat ?? ActiveFormatting(paragraph, start));
        var ranges = NestedFormattingRanges();
        if (ranges.Count > 1 || _nestedBlockAnchor is not null && ranges.Count > 0)
        {
            allSet = true;
            foreach (var range in ranges)
            {
                var offset = 0;
                foreach (var run in range.Paragraph.Runs)
                {
                    if (Math.Min(range.End, offset + run.Text.Length) > Math.Max(range.Start, offset) && !get(run.Formatting))
                        allSet = false;
                    offset += run.Text.Length;
                }
            }
            return ApplyNestedFormatting(format => set(format, !allSet));
        }
        if (start != end)
        {
            var offset = 0;
            allSet = true;
            foreach (var run in paragraph.Runs)
            {
                if (Math.Min(end, offset + run.Text.Length) > Math.Max(start, offset) && !get(run.Formatting))
                    allSet = false;
                offset += run.Text.Length;
            }
        }
        return ApplyNestedFormatting(format => set(format, !allSet));
    }

    private bool HandleNestedKey(KeyEventArgs e, bool wordGesture = false)
    {
        if (_nestedCaret is not { } caret)
            return false;
        if (ResolveNestedParagraph(caret) is not { } paragraph)
        {
            _nestedCaret = null;
            return true;
        }
        var ctrl = wordGesture || (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0;
        var shift = (e.KeyModifiers & KeyModifiers.Shift) != 0;
        if (_nestedBlockAnchor is not null && e.Key is Key.Back or Key.Delete or Key.Enter)
        {
            if (e.Key != Key.Enter) ReplaceNestedBlock(string.Empty);
            e.Handled = true;
            return true;
        }
        if (!shift && e.Key is Key.Back or Key.Delete && MergeNestedAtBoundary(caret, paragraph, e.Key == Key.Back))
        {
            _nestedPreferredX = null;
            e.Handled = true;
            return true;
        }
        if (e.Key == Key.Tab && !ctrl)
        {
            _nestedPreferredX = null;
            if (RestrictEditingPolicy.IsFormFieldEditingOnly)
                NavigateFormStop(!shift);
            else
                NavigateNestedTab(caret, paragraph, !shift);
            e.Handled = true;
            return true;
        }
        if (e.Key == Key.Tab && ctrl)
        {
            _nestedPreferredX = null;
            EditNestedText("\t");
            e.Handled = true;
            return true;
        }
        if (e.Key is Key.Up or Key.Down && !ctrl)
        {
            MoveNestedVertically(caret, e.Key == Key.Up ? -1 : 1, shift);
            e.Handled = true;
            InvalidateVisual();
            return true;
        }
        _nestedPreferredX = null;
        if (!ctrl && e.Key is Key.Home or Key.End && FindNestedCaretStop(caret) is { } currentLine)
        {
            var stops = _nestedCaretStops.Where(stop => stop.Block == currentLine.Block
                && stop.Address == currentLine.Address && ReferenceEquals(stop.Paragraph, currentLine.Paragraph)
                && Math.Abs(stop.Caret.Y - currentLine.Caret.Y) < 0.5);
            var edge = e.Key == Key.Home
                ? stops.MinBy(stop => stop.Offset) : stops.MaxBy(stop => stop.Offset);
            if (edge is not null)
            {
                _nestedPendingFormat = null;
                MoveNestedTo(edge, shift);
                e.Handled = true;
                InvalidateVisual();
                CaretMoved?.Invoke();
                return true;
            }
        }
        var length = paragraph.PlainText.Length;
        int WordBoundary(int offset, int direction) =>
            DocumentTextElements.WordBoundary(paragraph.PlainText, offset, direction > 0);
        if (!shift && HasNestedSelection() && e.Key is Key.Left or Key.Right && !ctrl)
        {
            var ranges = NestedSelectionRanges();
            NestedCaretStop? visualEdge = null;
            if (ranges.Count == 1 && FindNestedCaretStop(caret) is { Bidi: true } focus)
            {
                var anchor = _nestedCaretStops.Where(stop => stop.Block == caret.Block && stop.Address == caret.Address
                    && stop.Offset == _nestedAnchor && Math.Abs(stop.Caret.Y - focus.Caret.Y) < 0.5)
                    .OrderBy(stop => Math.Abs(stop.Caret.X - focus.Caret.X)).FirstOrDefault();
                if (anchor is not null && Math.Abs(anchor.Caret.X - focus.Caret.X) > 0.1)
                    visualEdge = (e.Key == Key.Left) == (anchor.Caret.X < focus.Caret.X) ? anchor : focus;
            }
            var range = e.Key == Key.Left ? ranges[0] : ranges[^1];
            MoveNestedTo(visualEdge ?? caret with { Address = range.Address, Paragraph = range.Paragraph,
                Offset = e.Key == Key.Left ? range.Start : range.End }, false);
            e.Handled = true;
            InvalidateVisual();
            return true;
        }
        var horizontalDelta = e.Key == Key.Left ? -1 : 1;
        if (!ctrl && e.Key is Key.Left or Key.Right)
        {
            if (TryMoveNestedBidiCaret(caret, horizontalDelta, shift, out var logicalDelta))
            {
                e.Handled = true;
                return true;
            }
            horizontalDelta = logicalDelta;
        }
        if (!ctrl && e.Key is Key.Left or Key.Right && (horizontalDelta < 0 ? caret.Offset == 0 : caret.Offset == length)
            && AdjacentNestedParagraph(caret, horizontalDelta) is { } adjacent)
        {
            MoveNestedTo(adjacent, shift);
            e.Handled = true;
            InvalidateVisual();
            CaretMoved?.Invoke();
            return true;
        }
        int? next = e.Key switch
        {
            Key.Left when !ctrl && !shift && _nestedAnchor != caret.Offset => Math.Min(_nestedAnchor, caret.Offset),
            Key.Right when !ctrl && !shift && _nestedAnchor != caret.Offset => Math.Max(_nestedAnchor, caret.Offset),
            Key.Left when ctrl => WordBoundary(caret.Offset, -1),
            Key.Right when ctrl => WordBoundary(caret.Offset, 1),
            Key.Left or Key.Right when !ctrl && horizontalDelta < 0 => DocumentTextElements.Previous(paragraph.PlainText, caret.Offset),
            Key.Left or Key.Right when !ctrl => DocumentTextElements.Next(paragraph.PlainText, caret.Offset),
            Key.Home => 0,
            Key.End => length,
            _ => null
        };
        if (next is { } offset)
        {
            _nestedPendingFormat = null;
            MoveNestedTo(caret with { Offset = offset }, shift);
        }
        else if (ctrl && e.Key == Key.A)
        {
            SelectAllNestedText(caret);
        }
        else if (ctrl && e.Key == Key.Z) Undo();
        else if (ctrl && e.Key == Key.Y) Redo();
        else if (ctrl && e.Key == Key.B) ToggleBold();
        else if (ctrl && e.Key == Key.I) ToggleItalic();
        else if (ctrl && e.Key == Key.U) ToggleUnderline();
        else if (!ctrl && shift && e.Key == Key.Enter) EditNestedText("\n");
        else if (!ctrl && !shift && e.Key == Key.Enter) SplitNestedParagraph(caret, paragraph);
        else if (ctrl && e.Key is Key.Back or Key.Delete)
        {
            if (_nestedAnchorParagraph is not null && HasNestedSelection())
            {
                EditNestedText(string.Empty, delete: true);
                e.Handled = true;
                return true;
            }
            if (_nestedAnchor == caret.Offset)
                _nestedAnchor = WordBoundary(caret.Offset, e.Key == Key.Back ? -1 : 1);
            EditNestedText(string.Empty, delete: true);
        }
        else if (!ctrl && e.Key is Key.Back or Key.Delete) EditNestedText(string.Empty, e.Key == Key.Back, delete: true);
        else if (e.Key == Key.Escape) { _nestedCaret = null; _nestedBlockAnchor = null; _nestedPendingFormat = null; }
        // Do not let unsupported nested gestures edit the enclosing cell or body.
        else if (e.Key is Key.Enter or Key.Tab or Key.Up or Key.Down) { }
        else return false;
        e.Handled = true;
        InvalidateVisual();
        return true;
    }
}
