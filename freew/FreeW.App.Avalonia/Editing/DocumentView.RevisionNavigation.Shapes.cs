using Avalonia;
using Avalonia.Threading;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    // Component entry point; the common revision dispatcher owns its own host/window admission.
    // This helper never uses editing permission or a committed-state availability token to view text.
    internal bool TryNavigateRevisionBodyShape(RevisionNavigationTarget packet)
    {
        if (!Dispatcher.UIThread.CheckAccess() || !packet.IsBody || packet.Shape is not { } target) return false;
        var document = _doc; var binding = _caretBindingIdentity; var session = _openDocumentSession;
        var lease = _documentViewLease; var legacyOwner = CommandOwnerEditor; var canonical = _hasOpenDocumentBinding;
        bool Current() => ReferenceEquals(document, _doc) && ReferenceEquals(document, CommandSourceDocument)
            && ReferenceEquals(binding, _caretBindingIdentity) && ReferenceEquals(session, _openDocumentSession)
            && ReferenceEquals(lease, _documentViewLease) && ReferenceEquals(legacyOwner, CommandOwnerEditor)
            && canonical == _hasOpenDocumentBinding && (!canonical || lease?.IsCurrent == true && IsSharedDocumentBindingCurrent)
            && (!HasBoundHistory || IsBoundHistoryCurrent) && packet.IsCurrent(document);
        if (!Current() || packet.TablePath.Count != 0
            || document.Blocks.ElementAtOrDefault(packet.RootIndex) is not Paragraph anchor
            || !ReferenceEquals(anchor, target.AnchorParagraph)
            || !ReferenceEquals(anchor.Runs.ElementAtOrDefault(target.AnchorRunIndex), target.AnchorRun)
            || !ReferenceEquals(target.Shape.TextParagraphs.ElementAtOrDefault(target.ParagraphIndex), packet.Paragraph)) return false;
        // Explicit empty means direct. Passing null to the legacy resolver inherits another group's path.
        var path = target.ChildPath.ToArray();
        if (path.Length == 0 ? target.Group is not null || !ReferenceEquals(target.AnchorRun.Shape, target.Shape)
            : !ReferenceEquals(target.AnchorRun.DrawingGroup, target.Group) || target.Group is null
                || !DrawingGroupChildPathResolver.TryGetChild(target.Group, path, out _, out var child) || !ReferenceEquals(child, target.Shape)) return false;

        // Rebuild actual native geometry for this request, then recheck the original source/lease.
        // No independently approximated rectangle or old source-index geometry is admitted.
        Relayout(Bounds.Width > 0 && double.IsFinite(Bounds.Width) ? Bounds.Width : FallbackWidth);
        if (!Current()) return false;
        var caret = ShapeTextPositionAtOffset(target.Shape, packet.RootIndex, target.AnchorRunIndex, target.ParagraphIndex, 0);
        if (!TryBodyShapeCaretRect(caret, path, out _)) return false;
        if (!Current()) return false;

        ClearPendingFontFormatting();
        _selectedFloating = null; _selectedInlineObject = null; _selectedFloatingGroupChild = null; _selectedFloatingObjects.Clear();
        ClearBodyNestedCaret(); ClearNativeNoteCaret();
        _cellCaret = null; _cellAnchor = null; _cellBlockAnchor = null; _cellBlockFocus = null;
        _hfCaret = null; _hfSelectionAnchor = null;
        _findNested = null; FindNestedMatch = null; _findMark = null; _bodyFindCueEndpoint = null;
        _caret = new(packet.RootIndex, anchor.Runs.Take(target.AnchorRunIndex).Sum(run => run.Text.Length));
        _selectionAnchor = _caret;
        _activeShapeTextChildPath = path.Length == 0 ? null : path;
        _shapeCaret = caret; _shapeSelectionAnchor = caret;
        CaretMoved?.Invoke();
        return Current() && _shapeCaret == caret
            && ShapeCaretPathsMatch(_activeShapeTextChildPath, path);
    }

    private static bool ShapeCaretPathsMatch(IReadOnlyList<int>? first, IReadOnlyList<int>? second) =>
        (first?.Count ?? 0) == 0 ? (second?.Count ?? 0) == 0
            : second is not null && first!.SequenceEqual(second);

    private bool TryBodyShapeCaretRect(out Rect rect)
    {
        rect = default;
        return _shapeCaret is { } caret && TryBodyShapeCaretRect(caret, _activeShapeTextChildPath, out rect);
    }

    private bool TryBodyShapeCaretRect(
        (int BlockIndex, int RunIndex, int TextParagraphIndex, int TextRunIndex, int Offset) caret,
        IReadOnlyList<int>? childPath, out Rect rect)
    {
        rect = default;
        var path = childPath?.ToArray() ?? [];
        if (!TryGetShapeTextTarget(caret.BlockIndex, caret.RunIndex, path, out _, out var shape)
            || !IsValidShapeTextPosition(shape, caret)) return false;
        FloatingShapeData? painted = null;
        IReadOnlyList<DocumentFloatTransform> parents = [];
        if (path.Length > 0)
        {
            if (!TryGetFloatingGroupChildGeometry(caret.BlockIndex, caret.RunIndex, path, out var geometry)
                || geometry.Child.Shape is not { } child || !ReferenceEquals(child.Model, shape)) return false;
            painted = child; parents = geometry.ParentTransforms;
        }
        else
        {
            var matches = _floatingShapes.Concat(_inlineShapes).Where(item => item.BlockIndex == caret.BlockIndex
                && item.RunIndex == caret.RunIndex && ReferenceEquals(item.Model, shape)
                && ShapeCaretPathsMatch(item.ChildPath, path)).Take(2).ToArray();
            if (matches.Length != 1) return false;
            painted = matches[0];
        }
        var stop = _shapeTextCaretStops.FirstOrDefault(item => item.BlockIndex == caret.BlockIndex
            && item.RunIndex == caret.RunIndex && item.TextParagraphIndex == caret.TextParagraphIndex
            && item.TextRunIndex == caret.TextRunIndex && item.Offset == caret.Offset
            && ShapeCaretPathsMatch(item.ChildPath, path));
        if (stop is null || painted.TextLayout is null) return false;
        var raw = new Rect(stop.X, stop.Y, 1.5, stop.Height);
        var corners = new[] { raw.TopLeft, raw.TopRight, raw.BottomRight, raw.BottomLeft }.Select(point =>
        {
            var textPoint = RotateAround(point, new Point(stop.RotationCenterX, stop.RotationCenterY), stop.RotationRadians);
            return DocumentViewLayoutPlanner.TransformPointThroughGroupChain(ToPlannerPoint(textPoint), ToPlannerRect(painted.Rect),
                painted.RotationAngle, painted.FlipH, painted.FlipV, parents);
        }).ToArray();
        var left = corners.Min(point => point.XDip); var top = corners.Min(point => point.YDip);
        var width = corners.Max(point => point.XDip) - left; var height = corners.Max(point => point.YDip) - top;
        if (!double.IsFinite(left) || !double.IsFinite(top) || !double.IsFinite(width) || !double.IsFinite(height)
            || width <= 0 || height <= 0) return false;
        rect = new(left, top, width, height); return true;
    }
}
