using Avalonia;
using Avalonia.Media;
using Avalonia.Input;
using FreeW.App.Presentation.Dialogs;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    // Coordinates here are visual hints. Only Address owns the paragraph; no numeric path
    // is reused as authority after a model edit, relayout, or owner notification.
    private sealed record NativeNoteParagraph(NoteParagraphAddress Address, int Block, Table Table,
        TableCell Cell, int Row, int Column, int ParagraphIndex);
    private sealed record NativeNoteCaret(NativeNoteParagraph Target, int Offset);
    private const double NativeNoteCaretWidth = 1.5;
    private NativeNoteCaret? _nativeNoteCaret;
    private NativeNoteCaret? _nativeNoteAnchor;
    private IPointer? _nativeNoteDragPointer;
    private readonly List<(Rect Bounds, NativeNoteParagraph Target)> _nativeNoteRegions = [];
    private bool HasNativeNoteCaret => _nativeNoteCaret is not null;
    private bool NativeNoteTargetIsCurrent(NativeNoteParagraph target) => IsLiveNoteBindingCurrent && target.Address.IsCurrent;
    private bool NativeNoteSelectionOwnersCurrent() => _nativeNoteCaret is { } caret && _nativeNoteAnchor is { } anchor
        && NativeNoteTargetIsCurrent(caret.Target) && NativeNoteTargetIsCurrent(anchor.Target);
    private KeyboardParagraph NoteKeyboardParagraph(NativeNoteParagraph target) =>
        new(target.Address.Paragraph, target.Block, target.Row, target.Column, target.ParagraphIndex, target);
    private void ClearNativeNoteCaret()
    {
        _nativeNoteCaret = null; _nativeNoteAnchor = null;
        var pointer = _nativeNoteDragPointer; _nativeNoteDragPointer = null; pointer?.Capture(null);
    }
    private void PlaceNativeNoteCaret(NativeNoteParagraph target, int offset, bool extend = false)
    {
        if (!NativeNoteTargetIsCurrent(target)) return;
        offset = Math.Clamp(offset, 0, KeyboardParagraphText(NoteKeyboardParagraph(target)).Length);
        if (TableStylePreviews.ActiveTarget is not null) CancelTableStylePreview();
        _selectedFloating = null; _selectedInlineObject = null; _selectedFloatingGroupChild = null; _selectedFloatingObjects.Clear();
        _nativeNoteCaret = new(target, offset);
        if (!extend || _nativeNoteAnchor is null) _nativeNoteAnchor = _nativeNoteCaret;
        _cellCaret = null; _cellAnchor = null; _cellBlockAnchor = null; _cellBlockFocus = null;
        _hfCaret = null; _hfSelectionAnchor = null; _shapeCaret = null;
        _caret = new(target.Block, offset); _selectionAnchor = _caret;
        _findNested = null; FindNestedMatch = null;
        ClearPendingFontFormatting(); InvalidateVisual(); CaretMoved?.Invoke();
    }
    private List<NativeNoteParagraph> NativeNoteParagraphs()
    {
        var result = new List<NativeNoteParagraph>();
        if (CurrentNoteOwner() is not { } owner) return result;
        for (var block = 0; block < _doc.Blocks.Count; block++)
            if (_doc.Blocks[block] is Table table && IsRecursiveNoteTable(table)) Walk(table, block);
        return result;
        void Walk(Table table, int block)
        {
            for (var row = 0; row < table.Rows.Count; row++)
                foreach (var projected in TableGridProjection.ProjectRow(table.Rows[row]))
                {
                    var cell = projected.Cell;
                    if (cell.VerticalMerge == VerticalMergeState.Continue) continue;
                    foreach (var item in owner.ContainerBlocks(owner.CellContainer(cell)))
                        if (item is Table nested) Walk(nested, block);
                        else if (item is Paragraph paragraph)
                            result.Add(new(owner.ParagraphAddress(paragraph), block, table, cell, row,
                                projected.StartColumn, cell.Paragraphs.IndexOf(paragraph)));
                }
        }
    }
    private bool TryPlaceNativeNoteParagraph(Paragraph paragraph, int rawOffset, bool atStart)
    {
        var target = NativeNoteParagraphs().FirstOrDefault(item => ReferenceEquals(item.Address.Paragraph, paragraph));
        if (target is null) return false;
        var offset = 0;
        if (!atStart && !TryMapCellFindBoundary(NoteKeyboardParagraph(target), rawOffset, true, out offset)) return true;
        PlaceNativeNoteCaret(target, offset); return true;
    }
    private void PlaceInitialRecursiveNoteCaret()
    {
        if (NativeNoteParagraphs().FirstOrDefault() is not { } target) return;
        var offset = 0; var source = target.Address.Paragraph;
        if (source.Runs.FirstOrDefault() is { } first && first.Text.Length == 0
            && first.NoteReferenceMark == (_liveNoteIsFootnote ? NoteReferenceMarkKind.Footnote : NoteReferenceMarkKind.Endnote))
        {
            var display = ResolveRunDisplayProjection(source, first, 0, target.Block, isTableCell: true);
            if (!display.IsHidden) offset = display.DisplayText.Length;
        }
        PlaceNativeNoteCaret(target, offset);
    }
    private bool IsRecursiveNoteTable(Table table) => HasLiveNoteBinding
        && table.Rows.SelectMany(row => row.Cells).Any(cell => cell.NestedTables.Count > 0);
    private bool HasRecursiveNoteTables() => _doc.Blocks.OfType<Table>().Any(IsRecursiveNoteTable);
    private bool TrySelectNativeNoteFind(FindReplaceSearchRequest request, FindReplaceNestedMatch match)
    {
        if (!HasRecursiveNoteTables() || match.SourceFirstParagraph is not { } paragraph
            || !ReferenceEquals(paragraph, match.SourceLastParagraph)) return false;
        var target = NativeNoteParagraphs().FirstOrDefault(item => ReferenceEquals(item.Address.Paragraph, paragraph));
        if (target is null) return false;
        var address = NoteKeyboardParagraph(target);
        if (!TryMapCellFindBoundary(address, match.Start, true, out var start)
            || !TryMapCellFindBoundary(address, match.EndOffset, true, out var end))
        {
            // A whole literal match establishes its own side of a textless note label. Keep the
            // general point mapper's atomic ambiguity fence; only the existing exact literal-range
            // mapper can admit this selection, excluding labels/fields/hidden or partial atoms.
            if (!TryMapNoteDraftFindRange(address, match.Start, match.EndOffset - match.Start,
                    out start, out end)) return false;
        }
        _findNested = null; FindNestedMatch = null;
        PlaceNativeNoteCaret(target, start); PlaceNativeNoteCaret(target, end, extend: true);
        _findNested = new(request, match, match.End, CaptureFindMarkCaret());
        CaptureNoteFindCueWitness(_findNested);
        Focus(); ScrollToCaretRequested?.Invoke(); return true;
    }
    private bool TryNativeNoteCaretRect(out Rect rect)
    {
        rect = default;
        if (_nativeNoteCaret is not { } caret || !NativeNoteTargetIsCurrent(caret.Target)) return false;
        var glyph = _placed.FirstOrDefault(item => ReferenceEquals(item.NoteTarget?.Address.Paragraph, caret.Target.Address.Paragraph)
            && item.CellParaOffset == caret.Offset);
        if (glyph.NoteTarget is null) return false;
        rect = new(glyph.X, glyph.Y, NativeNoteCaretWidth, glyph.LineHeight); return true;
    }
    private bool TryNativeNoteHit(Point point, bool extend)
    {
        if (!HasRecursiveNoteTables()) return false;
        if (_laidOutWidth < 0) Relayout(FallbackWidth);
        var glyphs = _placed.Where(item => item.NoteTarget is not null && _nativeNoteRegions.Any(region =>
            ReferenceEquals(region.Target, item.NoteTarget) && region.Bounds.Contains(point))).ToArray();
        if (glyphs.Length == 0) return false;
        var glyph = glyphs.OrderBy(item => Math.Abs(point.Y - item.Y - item.LineHeight / 2) * 1000 + Math.Abs(point.X - item.X)).First();
        if (point.Y < glyph.Y - 2 || point.Y > glyph.Y + glyph.LineHeight + 2) return false;
        var offset = glyph.CellParaOffset;
        if (!glyph.Sentinel && point.X > glyph.X + glyph.W / 2) offset += glyph.ShapedText?.Length ?? 1;
        PlaceNativeNoteCaret(glyph.NoteTarget!, offset, extend); return true;
    }
    private bool NativeNoteGlyphSelected(PlacedChar glyph, bool ownersCurrent) => ownersCurrent && glyph.NoteTarget is { } target
        && _nativeNoteCaret is { } caret && _nativeNoteAnchor is { } anchor
        && ReferenceEquals(caret.Target.Address.Paragraph, target.Address.Paragraph)
        && ReferenceEquals(anchor.Target.Address.Paragraph, target.Address.Paragraph)
        && glyph.CellParaOffset >= Math.Min(caret.Offset, anchor.Offset) && glyph.CellParaOffset < Math.Max(caret.Offset, anchor.Offset);

    private sealed record NoteFlowItem(NativeNoteParagraph? Paragraph, List<CellWrappedLine>? Lines,
        NoteTableMeasure? Table, double Before, double After, double MarkerInset, string? Marker, RunFormatting Format)
    { public double Height => Table?.Height ?? Before + Lines!.Sum(line => line.Height) + After; }
    private sealed record NoteCellMeasure(TableCell Cell, int Row, int Column, int Span, double Width,
        IReadOnlyList<NoteFlowItem> Flow, double Top, double Left, double Bottom, string? Fill, bool Borders);
    private sealed record NoteRowMeasure(TableRow Row, double Height, IReadOnlyList<NoteCellMeasure> Cells);
    private sealed record NoteTableMeasure(Table Table, IReadOnlyList<double> Widths, IReadOnlyList<NoteRowMeasure> Rows)
    { public double Height => Rows.Sum(row => row.Height); }

    private void LayoutRecursiveNoteTable(int block, Table table, double width)
    {
        var owner = CurrentNoteOwner()!; var markers = BuildTableNumberingMarkers(_doc);
        var measure = Measure(table, width);
        var glyphOffset = 0;
        var rootBorders = new List<BodyTableBorderSource>();
        foreach (var row in measure.Rows)
        {
            var y = ReserveContentY(row.Height);
            PlaceRow(measure, row, ColumnLeftFor(y), ContentYToPageSpaceY(y), rootBorders);
        }
        RegisterBodyTableBorderGroup(rootBorders, table);
        NoteTableMeasure Measure(Table current, double available)
        {
            var widths = ComputeColumnWidths(block, current, Math.Max(1, TableGridProjection.TableWidth(current)), available);
            var rows = new List<NoteRowMeasure>(); var style = current.TableStyleId is { } id ? DocumentTableStyle.FindById(id) : null;
            for (var r = 0; r < current.Rows.Count; r++)
            {
                var cells = new List<NoteCellMeasure>(); var height = Build("Ag", _doc.DefaultRun).Height;
                foreach (var projected in TableGridProjection.ProjectRow(current.Rows[r]))
                {
                    var cell = projected.Cell; var span = TableGridProjection.SpanWithinWidth(projected, widths.Length);
                    if (cell.VerticalMerge == VerticalMergeState.Continue || span == 0) continue;
                    var cellWidth = widths.Skip(projected.StartColumn).Take(span).Sum();
                    var margin = cell.Margins ?? current.DefaultCellMargins ?? TableCellMargins.Default; var left = margin.LeftPt * PxPerPoint; var top = margin.TopPt * PxPerPoint; var bottom = margin.BottomPt * PxPerPoint;
                    var inner = Math.Max(10, cellWidth - left - margin.RightPt * PxPerPoint);
                    var appearance = style?.ResolveCellStyle(r, current.Rows.Count, projected.StartColumn == 0,
                        projected.StartColumn + span == widths.Length, current.Formatting);
                    var flow = new List<NoteFlowItem>();
                    foreach (var item in owner.ContainerBlocks(owner.CellContainer(cell)))
                    {
                        if (item is Table nested) { flow.Add(new(null, null, Measure(nested, inner), 0, 0, 0, null, _doc.DefaultRun)); continue; }
                        var paragraph = (Paragraph)item;
                        var fmt = paragraph.Runs.FirstOrDefault() is { } firstRun ? ResolveRunFmt(firstRun, paragraph)
                            : ResolveRunFmt(ParagraphMarkFormatting.GetRawSeed(paragraph), paragraph, null);
                        if (appearance?.Bold == true) fmt = fmt with { Bold = true };
                        var pf = ResolveParagraphFmt(paragraph);
                        var spacing = (Before: pf.SpaceBeforeIsSet ? Math.Max(0, pf.SpaceBeforePt) * PxPerPoint : 0,
                            After: pf.SpaceAfterIsSet ? Math.Max(0, pf.SpaceAfterPt) * PxPerPoint : 0);
                        var marker = markers.TryGetValue(paragraph, out var number) ? number.Text : null;
                        var inset = marker is null ? 0 : Build(marker, fmt).WidthIncludingTrailingWhitespace + 6;
                        var lines = WrapCellLines(block, UsesImportedOrdinaryTableCellSpacing(current), cell, paragraph, fmt,
                            Math.Max(10, inner - inset), appearance?.Bold == true, captureDiagnostics: true);
                        flow.Add(new(new(owner.ParagraphAddress(paragraph), block, current, cell, r, projected.StartColumn,
                            cell.Paragraphs.IndexOf(paragraph)), lines, null, spacing.Before, spacing.After, inset, marker, fmt));
                    }
                    height = Math.Max(height, top + flow.Sum(item => item.Height) + bottom);
                    cells.Add(new(cell, r, projected.StartColumn, span, cellWidth, flow, top, left, bottom,
                        cell.ShadingColorHex ?? appearance?.FillHex, style?.Borders ?? current.Formatting.Borders));
                }
                rows.Add(new(current.Rows[r], ApplyAuthoredTableRowHeight(current.Rows[r], height), cells));
            }
            return new(current, widths, rows);
        }
        void PlaceTable(NoteTableMeasure nested, double x, double y)
        {
            var borders = new List<BodyTableBorderSource>();
            foreach (var row in nested.Rows) { PlaceRow(nested, row, x, y, borders); y += row.Height; }
            RegisterBodyTableBorderGroup(borders, nested.Table);
        }
        void PlaceRow(NoteTableMeasure measured, NoteRowMeasure row, double x, double y, List<BodyTableBorderSource> borders)
        {
            foreach (var cell in row.Cells)
            {
                var left = x + measured.Widths.Take(cell.Column).Sum();
                var height = TableCellVerticalLayoutPlanner.ResolveRegionHeight(measured.Table, measured.Rows.Select(item => item.Height).ToArray(), cell.Row, cell.Column);
                var rect = new Rect(left, y, cell.Width, height);
                var border = TableCellBorderVisualPlanner.Build(cell.Cell.Borders, PxPerPoint);
                borders.Add(new(_rects.Count, cell.Cell.Borders));
                _rects.Add((rect, cell.Fill is null ? null : BrushFor(cell.Fill), cell.Borders, border.HasVisibleEdges ? border : null));
                var cy = y + cell.Top + TableCellVerticalLayoutPlanner.ResolveContentOffset(cell.Cell.VerticalAlignment,
                    height, cell.Flow.Sum(item => item.Height), (cell.Top + cell.Bottom) / 2);
                foreach (var item in cell.Flow)
                {
                    if (item.Table is { } nested) { PlaceTable(nested, left + cell.Left, cy); cy += nested.Height; continue; }
                    var target = item.Paragraph!; var source = target.Address.Paragraph; cy += item.Before;
                    var hitBounds = new Rect(left + cell.Left, cy, Math.Max(10, cell.Width - cell.Left), item.Lines!.Sum(line => line.Height));
                    var paragraphPlacedStart = _placed.Count;
                    if (item.Marker is { } marker) _markers.Add(new(left + cell.Left, cy, marker, item.Format, source, ListMarkerOwnerKind.BodyTableCell));
                    var endX = left + cell.Left + item.MarkerInset; var endY = cy; var endHeight = Build("Ag", item.Format).Height; var endOffset = 0;
                    foreach (var line in item.Lines!)
                    {
                        var tx = left + cell.Left + item.MarkerInset; endY = cy; endHeight = line.Height;
                        if (line.LiteralPlan is not null)
                        {
                            var placedStart = _placed.Count; var literalStart = _cellLiteralLines.Count;
                            PlaceCellLiteralLine(block, target.Row, target.Column, target.ParagraphIndex, line, tx, cy, rect, ref glyphOffset);
                            for (var index = placedStart; index < _placed.Count; index++) _placed[index] = _placed[index] with { NoteTarget = target };
                            for (var index = literalStart; index < _cellLiteralLines.Count; index++) _cellLiteralLines[index] = _cellLiteralLines[index] with { NoteTarget = target };
                            endX = tx + line.LiteralLine!.Line.WidthIncludingTrailingWhitespace;
                        }
                        else foreach (var glyph in line.Items)
                        {
                            var run = source.Runs[glyph.RunIndex];
                            if (glyph.EmbeddedObject is { } embedded)
                                _inlineEmbeddedObjects.Add(new(new(tx, cy + Math.Max(0, line.Height - glyph.Height), glyph.Width, glyph.Height),
                                    embedded, embedded.Icon is null ? null : DecodeRenderedImage(embedded.Icon), block, glyph.RunIndex,
                                    target.Row, target.Column, target.ParagraphIndex));
                            var link = run.HyperlinkUrl is { Length: > 0 } || run.HyperlinkAnchor is { Length: > 0 }
                                ? new LinkInfo(run.HyperlinkUrl, run.HyperlinkAnchor, run.HyperlinkTooltip) : (LinkInfo?)null;
                            _placed.Add(new(block, glyphOffset++, tx, cy, glyph.Width, line.Height,
                                glyph.Hidden ? glyph.Formatting with { Hidden = true } : glyph.Formatting, glyph.Ch, false,
                                target.Row, target.Column, target.ParagraphIndex, glyph.DisplayOffset, CommentId: run.CommentId,
                                Revision: run.Revision, RevisionAuthor: run.RevisionAuthor, Link: link,
                                HasFormatRevision: run.FormatRevision is not null, EquationElement: glyph.EquationElement,
                                Control: glyph.Control, IsLegacyFormField: run.ComplexField?.FormField is not null, NoteTarget: target));
                            tx += glyph.Width; endX = tx;
                        }
                        endOffset = line.EndDisplayOffset; cy += line.Height;
                    }
                    _placed.Add(new(block, glyphOffset++, endX, endY, 0, endHeight, item.Format, '\0', true,
                        target.Row, target.Column, target.ParagraphIndex, endOffset, NoteTarget: target));
                    // A single glyph can exceed a narrow cell's wrap width. Include the actual
                    // placed glyph/caret extents, using only this paragraph's newly placed glyph range.
                    for (var index = paragraphPlacedStart; index < _placed.Count; index++)
                    {
                        var placed = _placed[index];
                        hitBounds = hitBounds.Union(new Rect(placed.X, placed.Y,
                            placed.Sentinel ? NativeNoteCaretWidth : placed.W, placed.LineHeight));
                    }
                    _nativeNoteRegions.Add((hitBounds, target));
                    cy += item.After;
                }
            }
        }
    }
}
