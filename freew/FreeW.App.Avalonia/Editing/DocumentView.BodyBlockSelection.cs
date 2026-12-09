using Avalonia.Media;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private sealed record BodyBlockSelection(DocumentBlockSelection Source, object Binding,
        object Session, object Bus, long Generation);
    private BodyBlockSelection? _bodyBlockSelection;

    private DocumentBlockSelection? CurrentBodyBlockSelection()
    {
        if (_bodyBlockSelection is not { } selection) return null;
        if (HasBoundHistory && !IsBoundHistoryCurrent || !IsQuickPartBodyDomain || !ReferenceEquals(selection.Source.Document, _doc)
            || !ReferenceEquals(selection.Binding, _caretBindingIdentity)
            || !ReferenceEquals(selection.Session, _editingSession) || !ReferenceEquals(selection.Bus, _bus)
            || selection.Generation != _clipboardModelGeneration || !selection.Source.IsCurrent)
        { _bodyBlockSelection = null; return null; }
        return selection.Source;
    }
    public bool HasBodyBlockSelection => CurrentBodyBlockSelection() is not null;
    public bool HasSelection => HasBodyBlockSelection || SelectedText.Length > 0;

    private void RetireBodyBlockSelection() => _bodyBlockSelection = null;
    private bool TrySelectAllBodyBlocks()
    {
        // Loading a leading BODY table intentionally starts in its first cell. Select All is
        // allowed to leave that flat BODY cell, but never a note, shape, H/F or nested story.
        if (HasHeaderFooterShapeCaretDomain || HasLiveNoteBinding || HasNativeNoteCaret
            || _shapeCaret is not null || _hfCaret is not null || _bodyNestedCaret is not null
            || CurrentFindNestedCueIsActive() || _doc.Blocks.Count == 0 || !_doc.Blocks.All(block => block is Table)) return false;
        if (HasBoundHistory && !IsBoundHistoryCurrent
            || !DocumentBlockSelection.TryCapture(_doc, _doc.Blocks[0], _doc.Blocks[^1], out var selection)) return true;
        _selectionAnchor = null; _cellCaret = null; _cellAnchor = null; _cellBlockAnchor = null; _cellBlockFocus = null;
        _cellLiteralAffinity = null; _pendingCellLiteralAffinity = null;
        _bodyBlockSelection = new(selection!, _caretBindingIdentity, _editingSession, _bus, _clipboardModelGeneration);
        ClearPendingFontFormatting();
        RaiseAutomationSelectionChanged();
        // An observer may have rebound the view or moved into a foreign story during publication.
        _ = CurrentBodyBlockSelection();
        InvalidateVisual(); return true;
    }
    private bool TryBodyBlockSelectedText(out string text)
    {
        text = string.Empty;
        if (CurrentBodyBlockSelection() is not { } selection) return false;
        text = string.Join("\n", selection.Blocks.Cast<Table>().Select(table => string.Join("\n", table.Rows.Select(row =>
            string.Join("\t", row.Cells.Select(cell => cell.PlainText))))));
        return true;
    }
    /// <summary>A fresh rich clipboard document from the same physical selection used by Copy and capture.</summary>
    public TextDocument? CaptureBodyBlockClipboardDocument()
    {
        if (CurrentBodyBlockSelection() is not { } selection) return null;
        var captured = QuickPartRichCapture.CaptureBlocks(_doc, selection.Blocks.Select(block => new QuickPartBlockSelection(block)).ToArray());
        return captured.Status == QuickPartRichCaptureStatus.Captured && ReferenceEquals(selection, CurrentBodyBlockSelection())
            ? captured.Content!.Materialize().Document : null;
    }
    private bool BodyBlockSelectionContains(global::Avalonia.Point point)
    {
        if (CurrentBodyBlockSelection() is not { } selection) return false;
        return _cellHits.Any(hit => hit.Rect.Contains(point) && hit.Block >= 0 && hit.Block < _doc.Blocks.Count
            && selection.Blocks.Any(block => ReferenceEquals(block, _doc.Blocks[hit.Block])));
    }
    private void DrawBodyBlockSelection(DrawingContext context)
    {
        if (CurrentBodyBlockSelection() is not { } selection) return;
        foreach (var (rect, block, _, _) in _cellHits)
            if (block >= 0 && block < _doc.Blocks.Count && selection.Blocks.Any(item => ReferenceEquals(item, _doc.Blocks[block])))
                context.FillRectangle(CellBlockSelectionBrush, rect);
    }
}
