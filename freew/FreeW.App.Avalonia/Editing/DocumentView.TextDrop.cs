using Avalonia;
using Avalonia.Input;
using FreeW.App.Presentation.DocumentView;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private void ConfigureTextDropTarget()
    {
        DragDrop.SetAllowDrop(this, true);
        DragDrop.AddDragOverHandler(this, OnTextDragOver);
        DragDrop.AddDropHandler(this, OnTextDrop);
    }

    private void OnTextDragOver(object? sender, DragEventArgs e)
    {
        if (e.DataTransfer.TryGetFiles() is not null || e.DataTransfer.TryGetText() is not { Length: > 0 })
            return;

        e.DragEffects = IsEditingLocked ? DragDropEffects.None : DragDropEffects.Copy;
        e.Handled = true;
    }

    private void OnTextDrop(object? sender, DragEventArgs e)
    {
        if (e.DataTransfer.TryGetFiles() is not null || e.DataTransfer.TryGetText() is not { Length: > 0 } text)
            return;

        e.DragEffects = TryDropText(e.GetPosition(this), text) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    internal bool TryDropText(Point point, string text)
    {
        if (IsEditingLocked || string.IsNullOrEmpty(text))
            return false;

        if (_shapeCaret is { } shape && TryResolveShapeTextCaret(point, shape, out var resolved))
        {
            SetShapeTextCaretPosition(resolved, false);
        }
        else if (_viewMode == DocumentViewMode.PrintLayout && TryHitTestHeaderFooter(point))
        {
            CaretMoved?.Invoke();
        }
        else if (TryPlaceNestedCaret(point, extend: false))
        {
            CaretMoved?.Invoke();
        }
        else
        {
            if (!TryHitTest(point, out var position))
                return false;

            _shapeCaret = null;
            _shapeSelectionAnchor = null;
            _hfCaret = null;
            _hfSelectionAnchor = null;
            _nestedBlockAnchor = null;
            _nestedCaret = null;
            _cellBlockAnchor = null;
            _cellBlockFocus = null;
            _selectionAnchor = position;
            _cellAnchor = _cellCaret;
            _caret = position;
            InvalidateVisual();
            CaretMoved?.Invoke();
        }

        Focus();
        return PasteMergeFormatting(text);
    }
}
