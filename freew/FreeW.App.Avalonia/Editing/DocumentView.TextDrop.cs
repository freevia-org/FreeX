using Avalonia;
using Avalonia.Input;
using Free.Shared.AppServices;
using Free.Shared.Shell.Avalonia;
using FreeW.App.Presentation.Dialogs;
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Editing;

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
        if (!CanAcceptContent(e.DataTransfer))
            return;

        e.DragEffects = IsEditingLocked ? DragDropEffects.None
            : _nativeBodyDragSource is not null || _nativeSelectionDrop is not null
                ? ChooseNativeDragEffect(e.KeyModifiers, e.DragEffects)
            : e.DragEffects & DragDropEffects.Copy;
        e.Handled = true;
    }

    private void OnTextDrop(object? sender, DragEventArgs e)
    {
        if (!CanAcceptContent(e.DataTransfer))
            return;

        if (_nativeSelectionDrop is { } drop)
        {
            var copy = ShouldCopyNativeDrop(e.KeyModifiers, e.DragEffects);
            drop(e.GetPosition(this), copy);
            // The local commit owns both edits; the source must not delete again.
            e.DragEffects = DragDropEffects.Copy;
            e.Handled = true;
            return;
        }

        if (_nativeBodyDragSource is not null)
        {
            TryHandleNativeBodyDrop(e.GetPosition(this), ShouldCopyNativeDrop(e.KeyModifiers, e.DragEffects));
            // The local move is already committed; do not ask the source to delete again.
            e.DragEffects = DragDropEffects.Copy;
            e.Handled = true;
            return;
        }

        var content = CaptureDropContent(e.DataTransfer);
        e.DragEffects = TryDropContent(e.GetPosition(this), content) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    internal static bool ShouldCopyNativeDrop(KeyModifiers modifiers, DragDropEffects effects) =>
        (modifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0
        || (effects & DragDropEffects.Move) == 0;

    internal static DragDropEffects ChooseNativeDragEffect(KeyModifiers modifiers, DragDropEffects effects)
    {
        var copyRequested = (modifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0;
        if (!copyRequested && (effects & DragDropEffects.Move) != 0)
            return DragDropEffects.Move;
        return effects & DragDropEffects.Copy;
    }

    private static bool CanAcceptContent(IDataTransfer transfer) =>
        !transfer.Formats.Contains(DataFormat.File)
        && (transfer.Formats.Contains(DataFormat.Text) || transfer.Formats.Contains(DataFormat.Bitmap)
            || transfer.Formats.Contains(AvaloniaPlatformClipboard.OriginalPngFormat)
            || FreeWClipboardApplicationWorkflow.PasteSpecialReadRequest.CustomFormats.Any(format =>
                transfer.Formats.Contains(format.Kind == PlatformClipboardDataKind.Text
                    ? (DataFormat)AvaloniaPlatformClipboard.CreateStringFormat(format)
                    : AvaloniaPlatformClipboard.CreateBytesFormat(format))));

    internal static PlatformClipboardContent CaptureDropContent(IDataTransfer transfer)
    {
        var custom = new List<PlatformClipboardData>();
        foreach (var format in FreeWClipboardApplicationWorkflow.PasteSpecialReadRequest.CustomFormats)
        {
            try
            {
                if (format.Kind == PlatformClipboardDataKind.Text)
                {
                    if (transfer.TryGetValue(AvaloniaPlatformClipboard.CreateStringFormat(format)) is { } text)
                        custom.Add(PlatformClipboardData.FromText(format.Name, text, format.Scope));
                }
                else if (transfer.TryGetValue(AvaloniaPlatformClipboard.CreateBytesFormat(format)) is { } bytes)
                    custom.Add(PlatformClipboardData.FromBytes(format.Name, bytes, format.Scope));
            }
            catch (Exception)
            {
                // A source may advertise a format it cannot deliver; retain the other formats.
            }
        }

        PlatformClipboardImage? image = null;
        try
        {
            // FreeW and other shared-shell sources carry the original encoded PNG alongside
            // the platform bitmap. Prefer it so a drop does not re-encode or lose metadata.
            if (transfer.TryGetValue(AvaloniaPlatformClipboard.OriginalPngFormat) is { } png
                && AvaloniaPlatformClipboard.HasPngSignature(png))
            {
                image = new PlatformClipboardImage(png);
            }
            else
            {
                using var bitmap = transfer.TryGetBitmap();
                if (bitmap is not null)
                {
                    using var stream = new System.IO.MemoryStream();
                    bitmap.Save(stream);
                    if (stream.Length > 0)
                        image = new PlatformClipboardImage(stream.ToArray(), bitmap.PixelSize.Width, bitmap.PixelSize.Height);
                }
            }
        }
        catch (Exception)
        {
            // Text and rich formats can still be used if the bitmap cannot be read.
        }

        return new PlatformClipboardContent(transfer.TryGetText(), Image: image, CustomData: custom);
    }

    internal bool TryDropText(Point point, string text) => TryDropContent(point, new PlatformClipboardContent(text));

    internal bool TryDropContent(Point point, PlatformClipboardContent content)
    {
        var transfer = FreeWClipboardApplicationWorkflow.DecodeContent(content);
        if (IsEditingLocked || transfer.Payload is not { } payload)
            return false;
        var plan = FreeWClipboardApplicationWorkflow.PlanPaste(payload, PasteSpecialOption.KeepSourceFormatting);
        if (!PlaceDropCaret(point))
            return false;
        Focus();
        if (plan.RichDocument is not { } rich)
            return PasteMergeFormatting(plan.Text);
        if (!PasteKeepSourceFormatting(rich, plan.MergeRichFormatting))
            return PasteMergeFormatting(plan.Text);
        if (plan.RichDocumentIsSynthesizedImage)
            PasteMergeFormatting(plan.Text);
        return true;
    }

    private bool PlaceDropCaret(Point point)
    {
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

        return true;
    }
}
