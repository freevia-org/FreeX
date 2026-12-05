using Avalonia;
using Avalonia.Input;
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Dialogs;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    // Body roots retain their canonical owner. These are source identities, not visual row ordinals.
    private sealed record BodyNestedParagraph(TextDocument Document, Paragraph Source, ParagraphFormattingTarget Owner,
        int Block, Table Table, TableCell Cell, int Row, int Column, int ParagraphIndex,
        IReadOnlyList<(int RowIndex, int CellStartColumn, int NestedTableIndex)> Ancestors);
    private sealed record BodyNestedCaret(BodyNestedParagraph Target, int Offset);
    private const double BodyNestedCaretWidth = 1.5;
    private BodyNestedCaret? _bodyNestedCaret;
    private BodyNestedCaret? _bodyNestedAnchor;
    private IPointer? _bodyNestedDragPointer;
    private readonly List<(int SurfaceIndex, Rect InitialSurface, Rect Bounds, BodyNestedParagraph Target)> _bodyNestedRegions = [];

    private BodyNestedParagraph CaptureBodyNestedParagraph(int block, Table table, TableCell cell,
        int row, int column, int paragraph, IReadOnlyList<(int RowIndex, int CellStartColumn, int NestedTableIndex)> ancestors)
    {
        var source = cell.Paragraphs[paragraph];
        var path = Array.AsReadOnly(ancestors.ToArray());
        return new(_doc, source, ParagraphFormattingTarget.ForCellPath(_doc, block, path, row, column, paragraph, source),
            block, table, cell, row, column, paragraph, path);
    }

    private static IEnumerable<Block> BodyCellOrderedBlocks(TableCell cell)
    {
        if (cell.NestedTableParagraphOffsets.Count > cell.NestedTables.Count
            || cell.NestedTables.Count > 0 && cell.Paragraphs.Count == 0)
            throw new InvalidOperationException("A nested body cell must retain its final paragraph and valid ordering hints.");
        var previous = 0;
        foreach (var offset in cell.NestedTableParagraphOffsets)
        {
            if (offset < previous || offset < 0 || offset >= cell.Paragraphs.Count)
                throw new InvalidOperationException("Explicit nested body table offsets must be ordered and precede the final paragraph.");
            previous = offset;
        }
        // Missing hints are a documented model-builder shorthand for zero. Resolve them without
        // filling the raw list; a missing tail can therefore precede an explicitly later child.
        for (var paragraph = 0; paragraph < cell.Paragraphs.Count; paragraph++)
        {
            for (var child = 0; child < cell.NestedTables.Count; child++)
                if ((child < cell.NestedTableParagraphOffsets.Count ? cell.NestedTableParagraphOffsets[child] : 0) == paragraph)
                    yield return cell.NestedTables[child];
            yield return cell.Paragraphs[paragraph];
        }
    }

    private static bool ContainsBodyNestedTable(Table table) => table.Rows.Any(row => row.Cells.Any(cell => cell.NestedTables.Count > 0));
    private IEnumerable<BodyNestedParagraph> BodyNestedParagraphs(int block, Table root)
    {
        return Walk(root, []);
        IEnumerable<BodyNestedParagraph> Walk(Table table,
            IReadOnlyList<(int RowIndex, int CellStartColumn, int NestedTableIndex)> ancestors)
        {
            if (ancestors.Count > 64) throw new InvalidOperationException("Nested body tables are too deep.");
            for (var row = 0; row < table.Rows.Count; row++)
                foreach (var projected in TableGridProjection.ProjectRow(table.Rows[row]))
                {
                    var cell = projected.Cell;
                    if (cell.VerticalMerge == VerticalMergeState.Continue) continue;
                    foreach (var item in BodyCellOrderedBlocks(cell))
                        if (item is Table child)
                            foreach (var paragraph in Walk(child, ancestors.Append((row, projected.StartColumn,
                                cell.NestedTables.IndexOf(child))).ToArray())) yield return paragraph;
                        else if (item is Paragraph source)
                            yield return CaptureBodyNestedParagraph(block, table, cell, row, projected.StartColumn,
                                cell.Paragraphs.IndexOf(source), ancestors);
                }
        }
    }

    private KeyboardParagraph BodyNestedKeyboardParagraph(BodyNestedParagraph target) =>
        new(target.Source, target.Block, target.Row, target.Column, target.ParagraphIndex, BodyTarget: target);

    private bool BodyNestedCurrent(BodyNestedParagraph target) =>
        ReferenceEquals(target.Document, _doc) && target.Owner.IsCurrent;

    private void ClearBodyNestedCaret()
    {
        _bodyNestedCaret = null; _bodyNestedAnchor = null;
    }

    private void PlaceBodyNestedCaret(BodyNestedParagraph target, int offset, bool extend = false)
    {
        if (!BodyNestedCurrent(target)) return;
        offset = Math.Clamp(offset, 0, KeyboardParagraphText(BodyNestedKeyboardParagraph(target)).Length);
        _selectedFloating = null; _selectedInlineObject = null; _selectedFloatingGroupChild = null; _selectedFloatingObjects.Clear();
        _bodyNestedCaret = new(target, offset);
        if (!extend || _bodyNestedAnchor is null) _bodyNestedAnchor = _bodyNestedCaret;
        ClearNativeNoteCaret();
        _cellCaret = null; _cellAnchor = null; _cellBlockAnchor = null; _cellBlockFocus = null;
        _hfCaret = null; _hfSelectionAnchor = null; _shapeCaret = null;
        _caret = new(target.Block, BodyNestedGlyphOffset(target, offset)); _selectionAnchor = _caret;
        _findNested = null; FindNestedMatch = null;
        ClearPendingFontFormatting(); InvalidateVisual(); CaretMoved?.Invoke();
    }

    private int BodyNestedGlyphOffset(BodyNestedParagraph target, int offset) =>
        _placed.FirstOrDefault(glyph => ReferenceEquals(glyph.BodyTarget?.Source, target.Source)
            && glyph.CellParaOffset == offset).Offset;

    private bool TryBodyNestedCaretRect(out Rect rect)
    {
        rect = default;
        if (_bodyNestedCaret is not { } caret || !BodyNestedCurrent(caret.Target)) return false;
        var glyph = _placed.FirstOrDefault(item => ReferenceEquals(item.BodyTarget?.Source, caret.Target.Source)
            && item.CellParaOffset == caret.Offset);
        if (glyph.BodyTarget is null) return false;
        rect = new(glyph.X, glyph.Y, BodyNestedCaretWidth, glyph.LineHeight); return true;
    }

    private bool TryBodyNestedHit(Point point, bool extend)
    {
        if (_laidOutWidth < 0) Relayout(FallbackWidth);
        var targets = _bodyNestedRegions.Where(region => region.SurfaceIndex < _rects.Count
            && region.Bounds.Translate(_rects[region.SurfaceIndex].Rect.Position - region.InitialSurface.Position).Contains(point))
            .Select(region => region.Target).ToArray();
        var glyph = _placed.Where(item => item.BodyTarget is { } target && targets.Contains(target))
            .OrderBy(item => Math.Abs(point.Y - item.Y - item.LineHeight / 2) * 1000 + Math.Abs(point.X - item.X))
            .Cast<PlacedChar?>().FirstOrDefault();
        if (glyph is not { } hit || hit.BodyTarget is not { } source) return false;
        var offset = hit.CellParaOffset;
        if (!hit.Sentinel && point.X > hit.X + hit.W / 2) offset += hit.ShapedText?.Length ?? 1;
        PlaceBodyNestedCaret(source, offset, extend); return true;
    }

    private bool BodyNestedSelectionOwnersCurrent() => _bodyNestedCaret is { } caret && _bodyNestedAnchor is { } anchor
        && BodyNestedCurrent(caret.Target) && BodyNestedCurrent(anchor.Target);

    private bool BodyNestedGlyphSelected(PlacedChar glyph, bool ownersCurrent) => ownersCurrent && glyph.BodyTarget is { } target
        && _bodyNestedCaret is { } caret && _bodyNestedAnchor is { } anchor
        && ReferenceEquals(caret.Target.Source, target.Source) && ReferenceEquals(anchor.Target.Source, target.Source)
        && glyph.CellParaOffset >= Math.Min(caret.Offset, anchor.Offset)
        && glyph.CellParaOffset < Math.Max(caret.Offset, anchor.Offset);

    private bool TrySelectBodyNestedFind(FindReplaceSearchRequest request, FindReplaceNestedMatch match)
    {
        if (HasLiveNoteBinding || match.SourceFirstParagraph is not { } paragraph
            || !ReferenceEquals(paragraph, match.SourceLastParagraph)) return false;
        if (_laidOutWidth < 0) Relayout(FallbackWidth);
        var target = _bodyNestedRegions.Select(region => region.Target).FirstOrDefault(item => ReferenceEquals(item.Source, paragraph));
        if (target is null || !TryMapCellFindBoundary(BodyNestedKeyboardParagraph(target), match.Start, true, out var start)
            || !TryMapCellFindBoundary(BodyNestedKeyboardParagraph(target), match.EndOffset, true, out var end)) return false;
        PlaceBodyNestedCaret(target, start); PlaceBodyNestedCaret(target, end, extend: true);
        _findNested = new(request, match, match.End, CaptureFindMarkCaret());
        Focus(); ScrollToCaretRequested?.Invoke(); return true;
    }

    // Consume this story before legacy flat-cell/body routes, including stale targets and boundaries.
    private bool TryEditBodyNestedText(string text)
    {
        if (_bodyNestedCaret is not { } caret) return false;
        if (!BodyNestedCurrent(caret.Target) || !caret.Target.Owner.CanFormat || IsEditingLocked
            || text.IndexOfAny(['\r', '\n']) >= 0) return true;
        if (!TryReplaceDisplaySelection(text, out _)) TryInsertDisplayText(text);
        return true;
    }

    private IDocumentCommand CreateDisplayRunEditCommand(KeyboardParagraph address, Action<Paragraph> edit)
    {
        if (address.BodyTarget is not { } target)
            return address.RowIndex < 0 ? new ReplaceParagraphRunsCommand(address.BlockIndex, edit)
                : new ReplaceCellParagraphRunsCommand(address.BlockIndex, address.RowIndex,
                    address.GridColumnIndex, address.ParagraphIndex, edit);
        if (!BodyNestedCurrent(target) || !target.Owner.CanFormat)
            throw new InvalidOperationException("The nested body text no longer has its original editable owner.");
        var draft = new Paragraph();
        draft.Runs.AddRange(address.Model.Runs.Select(run => RevisionEditPlanner.CloneRunWithText(run, run.Text)));
        draft.BookmarkBoundaries.AddRange(address.Model.BookmarkBoundaries);
        edit(draft);
        var plan = new StoryParagraphRunEditPlan(draft.Runs.ToArray(), draft.BookmarkBoundaries.ToArray(), 0, 0, 0);
        return SourceBoundParagraphRunEditCommand.ForCellPath(_doc, target.Block, target.Ancestors,
            target.Row, target.Column, target.ParagraphIndex, target.Source, plan);
    }

    private void ExecuteDisplayRunEdit(KeyboardParagraph address, IDocumentCommand command, Action placeCaret)
    {
        if (address.BodyTarget is null) { ExecuteTextEditWithCaretHistory(command, placeCaret); return; }
        // The quiet scope preserves the inner command's real source preflight around UI state history.
        RunTextGesture(command.Label, () => { _bus.Execute(command); placeCaret(); });
    }

}
