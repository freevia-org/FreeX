using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Free.Shared.Shell.Avalonia;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private PointerPressedEventArgs? _bodyDragPress;
    private PointerPressedEventArgs? _selectionDragPress;
    private Action<Point, bool>? _nativeSelectionDrop;
    private (DocPosition Start, DocPosition End)? _nativeBodyDragSource;
    private long _nativeDragDocumentVersion;
    private bool _nativeBodyDropHandled;

    private X11TextDragSource? TryCreateX11DragSource(Free.Shared.AppServices.PlatformClipboardContent content)
    {
        var handle = TopLevel.GetTopLevel(this)?.TryGetPlatformHandle();
        return OperatingSystem.IsLinux() && LinuxDragTransportPolicy.IsX11Surface(handle?.HandleDescriptor, handle?.Handle ?? 0)
            ? X11TextDragSource.TryCreate(content) : null;
    }

    private bool CanUseNativeDragFallback()
    {
        var handle = TopLevel.GetTopLevel(this)?.TryGetPlatformHandle();
        return LinuxDragTransportPolicy.CanUseNativeFallback(handle?.HandleDescriptor, handle?.Handle ?? 0,
            !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY")));
    }

    private bool IsOutsideNativeDragSurface(Point point)
    {
        if (!new Rect(Bounds.Size).Contains(point))
            return true;
        var top = TopLevel.GetTopLevel(this);
        return top is not null && this.TranslatePoint(point, top) is { } inWindow
            && !new Rect(top.ClientSize).Contains(inWindow);
    }

    private bool TryStartX11SelectionDrag(IPointer? pointer, bool canMove, Func<bool> selectionCurrent,
        Action suspend, Action resume, Action delete, Action<Point, bool> localDrop)
    {
        if (!OperatingSystem.IsLinux())
            return false;
        var (document, ranges) = GetSelectionRichSnapshot();
        var rich = FreeWClipboardApplicationWorkflow.BuildSelectionRichDocument(document, ranges);
        var native = FreeWClipboardApplicationWorkflow.BuildSelectionNativeDocument(document, ranges);
        var content = FreeWClipboardApplicationWorkflow.CreateWriteContent(SelectedText, rich, native);
        if (content is null)
            return false;
        var transport = TryCreateX11DragSource(content);
        if (transport is null)
        {
            if (_nativeSelectionDrop is not null
                || !CanUseNativeDragFallback()
                || _selectionDragPress is not { } press)
                return false;
            var nativeVersion = _nativeDragDocumentVersion;
            bool NativeCurrent() => ReferenceEquals(document, _doc)
                && nativeVersion == _nativeDragDocumentVersion && selectionCurrent();
            _selectionDragPress = null;
            suspend();
            pointer?.Capture(null);
            Cursor = Cursor.Default;
            _nativeSelectionDrop = (point, copy) =>
            {
                if (!NativeCurrent()) return;
                resume();
                localDrop(point, copy || !canMove);
            };
            _ = RunNativeSelectionDrag(press, content, canMove, NativeCurrent, delete);
            return true;
        }
        var version = _nativeDragDocumentVersion;
        bool Current() => ReferenceEquals(document, _doc) && version == _nativeDragDocumentVersion && selectionCurrent();
        suspend();
        pointer?.Capture(null);
        Cursor = Cursor.Default;
        _ = RunX11SelectionDrag(transport, canMove, Current, resume, delete, pointer);
        return true;
    }

    private async Task RunNativeSelectionDrag(PointerPressedEventArgs press,
        Free.Shared.AppServices.PlatformClipboardContent content, bool canMove, Func<bool> current, Action delete)
    {
        try
        {
            var transfer = AvaloniaPlatformClipboard.BuildDataTransfer(content, out var bitmap);
            using (bitmap)
            {
                var allowed = DragDropEffects.Copy | (canMove ? DragDropEffects.Move : DragDropEffects.None);
                var effect = await DragDrop.DoDragDropAsync(press, transfer, allowed);
                // Local non-body drops negotiate copy; only an accepted external move may delete.
                if (effect == DragDropEffects.Move && canMove && current() && !IsEditingLocked && !TrackChangesEnabled)
                    delete();
            }
        }
        catch (Exception)
        {
            // A rejected native session must not change the source selection.
        }
        finally
        {
            _nativeSelectionDrop = null;
            InvalidateVisual();
        }
    }

    private async Task RunX11SelectionDrag(X11TextDragSource transport, bool canMove, Func<bool> current,
        Action resume, Action delete, IPointer? pointer)
    {
        using (transport)
        {
            try
            {
                var effect = await transport.RunAsync(canMove, (x, y) =>
                {
                    var top = TopLevel.GetTopLevel(this);
                    return top is not null && top.TranslatePoint(top.PointToClient(new PixelPoint(x, y)), this) is { } p
                        && new Rect(Bounds.Size).Contains(p);
                });
                if (!current()) return;
                if (effect == DragDropEffects.Link)
                {
                    resume();
                    pointer?.Capture(this);
                }
                else if (effect == DragDropEffects.Move && canMove && !IsEditingLocked && !TrackChangesEnabled)
                    delete();
            }
            catch (Exception)
            {
                // A failed native drag leaves the source selection intact.
            }
            finally
            {
                InvalidateVisual();
            }
        }
    }

    private void StartNativeBodyDrag()
    {
        if (_bodyDragPress is not { } press || _bodyDragSourceSelection is not { } source
            || _nativeBodyDragSource is not null)
            return;

        var (document, ranges) = GetSelectionRichSnapshot();
        var rich = FreeWClipboardApplicationWorkflow.BuildSelectionRichDocument(document, ranges);
        var native = FreeWClipboardApplicationWorkflow.BuildSelectionNativeDocument(document, ranges);
        var content = FreeWClipboardApplicationWorkflow.CreateWriteContent(SelectedText, rich, native);
        if (content is null)
            return;

        var canMove = CanMoveNativeSelection();
        var x11 = TryCreateX11DragSource(content);
        if (OperatingSystem.IsLinux() && x11 is null
            && !CanUseNativeDragFallback())
            return; // Retain the captured in-editor gesture when no native display is available.
        // Let Avalonia negotiate a drag on backends without our X11 transport.
        // RunNativeBodyDrag preserves the source if the backend rejects the drag.
        var version = _nativeDragDocumentVersion;
        var originalDocument = _doc;
        _nativeBodyDragSource = source;
        _nativeBodyDropHandled = false;
        var pointer = _bodyDragPointer;
        _bodyDragPending = _bodyDragActive = false;
        _bodyDragSourceSelection = null;
        _bodyDragPointer = null;
        _bodyDragPress = null;
        Cursor = Cursor.Default;
        pointer?.Capture(null);
        if (x11 is not null)
            _ = RunX11BodyDrag(x11, pointer, source, originalDocument, version, canMove);
        else
            RunNativeBodyDrag(press, content, source, originalDocument, version, canMove);
    }

    private async Task RunX11BodyDrag(X11TextDragSource transport, IPointer? pointer,
        (DocPosition Start, DocPosition End) source, TextDocument document, long version, bool canMove)
    {
        try
        {
            await RunX11BodyDragAsync(transport, pointer, source, document, version, canMove);
        }
        catch (Exception)
        {
            // Native drag cleanup must not escape the input event boundary.
        }
    }

    private async Task RunX11BodyDragAsync(X11TextDragSource transport, IPointer? pointer,
        (DocPosition Start, DocPosition End) source, TextDocument document, long version, bool canMove)
    {
        using (transport)
        {
            try
            {
                var effect = await transport.RunAsync(canMove, (x, y) =>
                {
                    var top = TopLevel.GetTopLevel(this);
                    return top is not null && top.TranslatePoint(top.PointToClient(new PixelPoint(x, y)), this) is { } p
                        && new Rect(Bounds.Size).Contains(p);
                });
                if (effect == DragDropEffects.Link && ReferenceEquals(document, _doc)
                    && version == _nativeDragDocumentVersion && NormalizedSelection() == source)
                {
                    _bodyDragPending = _bodyDragActive = true;
                    _bodyDragSourceSelection = source;
                    _bodyDragPointer = pointer;
                    pointer?.Capture(this);
                }
                if (effect == DragDropEffects.Move && canMove && ReferenceEquals(document, _doc)
                    && version == _nativeDragDocumentVersion && NormalizedSelection() == source && !IsEditingLocked)
                    DeleteSelection();
            }
            catch (Exception)
            {
                // A failed native drag leaves the source selection intact.
            }
            finally
            {
                _nativeBodyDragSource = null;
                _nativeBodyDropHandled = false;
                InvalidateVisual();
            }
        }
    }

    internal bool CanMoveNativeSelection()
    {
        return NormalizedSelection() is { } source && !IsEditingLocked && !TrackChangesEnabled
            && !SelectionReachesLockedContentControl(source)
            && Enumerable.Range(source.Start.Block, source.End.Block - source.Start.Block + 1)
                .All(index => index >= 0 && index < _doc.Blocks.Count
                    && _doc.Blocks[index] is Paragraph paragraph && IsEditable(paragraph));
    }

    private async void RunNativeBodyDrag(
        PointerPressedEventArgs press, Free.Shared.AppServices.PlatformClipboardContent content,
        (DocPosition Start, DocPosition End) source, TextDocument document, long version, bool canMove)
    {
        try
        {
            var transfer = AvaloniaPlatformClipboard.BuildDataTransfer(content, out var bitmap);
            using (bitmap)
            {
                var allowed = DragDropEffects.Copy | (canMove ? DragDropEffects.Move : DragDropEffects.None);
                var effect = await DragDrop.DoDragDropAsync(press, transfer, allowed);
                // Never delete after a cancelled/copy drop, a local drop, or an intervening edit.
                if (effect == DragDropEffects.Move && canMove && !_nativeBodyDropHandled
                    && ReferenceEquals(document, _doc) && version == _nativeDragDocumentVersion
                    && NormalizedSelection() == source && !IsEditingLocked)
                    DeleteSelection();
            }
        }
        catch (Exception)
        {
            // Some backends do not support native drag sessions. The source remains intact.
        }
        finally
        {
            _nativeBodyDragSource = null;
            _nativeBodyDropHandled = false;
            InvalidateVisual();
        }
    }

    private bool TryHandleNativeBodyDrop(Point point, bool copy)
    {
        if (_nativeBodyDragSource is not { } source)
            return false;
        _nativeBodyDropHandled = true;
        if (NormalizedSelection() == source)
            TryCommitBodyTextDragMove(source, point, copy);
        return true;
    }
}
