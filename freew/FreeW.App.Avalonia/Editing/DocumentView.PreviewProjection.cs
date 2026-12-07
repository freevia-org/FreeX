using Avalonia;
using Avalonia.Media;
using FreeW.App.Presentation.Editing;
using FreeW.Core.IO;
using FreeW.Core.Model;
using DrawingGroup = Avalonia.Media.DrawingGroup;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private enum DrawingPreviewFamily { Paragraph, Table, Chart, SmartArt, Design }
    private DrawingPreviewProjection? _drawingPreview;
    private DrawingPreviewFamily? _invalidatedDrawingPreview;

    // This is a drawing/layout owner, never an editor attachment or a command authority. In
    // particular, the real view's _doc/_bus/session are not temporarily replaced during Render.
    private sealed class DrawingPreviewProjection(
        DrawingPreviewFamily family, DocumentView surface, Func<bool> isCurrent, object? target,
        DrawingPreviewPolicyMap mapping) : IDisposable
    {
        public DrawingPreviewFamily Family { get; } = family;
        public DocumentView Surface { get; } = surface;
        public Func<bool> IsCurrent { get; } = isCurrent;
        public object? Target { get; } = target;
        public DrawingPreviewPolicyMap Mapping { get; } = mapping;
        public void Dispose() => Surface.Dispose();
    }

    private void DropDrawingPreview(bool invalidated = false)
    {
        var previous = _drawingPreview;
        _drawingPreview = null;
        if (previous is null) return;
        if (invalidated) _invalidatedDrawingPreview = previous.Family;
        try { previous.Dispose(); }
        finally { InvalidateLayoutAndVisual(); }
    }

    private void DropDrawingPreviewForInput()
    {
        var hadPreview = _drawingPreview is not null;
        DropDrawingPreview();
        _invalidatedDrawingPreview = null;
        // Pointer/native input must never hit-test against the snapshot's changed layout, or stale
        // canonical geometry left over from before the hover resized its host.
        if (hadPreview) RelayoutSafely(Bounds.Width > 0 ? Bounds.Width : FallbackWidth);
    }

    private bool PreviewOnDrawingSurface(DrawingPreviewFamily family, object? target,
        Func<bool> targetIsCurrent, Func<DocumentView, bool> apply)
    {
        if (_drawingPreview is { } existing
            && (existing.Family != family || !existing.IsCurrent()))
            DropDrawingPreview();
        if (_drawingPreview is null)
        {
            if (_documentViewLease?.IsCurrent != true || _openDocumentSession is not { } owner)
                return false;
            var state = owner.GetCommittedState();
            if (state.Availability is not (DocumentCommittedStateAvailability.Available
                or DocumentCommittedStateAvailability.Uncertain) || !targetIsCurrent()) return false;
            var binding = _caretBindingIdentity;
            var source = _doc;
            var generation = _clipboardModelGeneration;
            var styles = source.Styles.Select(pair => (pair.Key, Style: pair.Value,
                Run: pair.Value.Run, Paragraph: pair.Value.Paragraph,
                Tabs: pair.Value.Paragraph.TabStops.ToArray())).ToArray();
            var defaultRun = source.DefaultRun;
            var defaultParagraph = source.DefaultParagraph;
            var defaultTabs = defaultParagraph.TabStops.ToArray();
            var theme = source.Theme;
            bool CatalogCurrent() => source.Styles.Count == styles.Length
                && styles.All(item => source.Styles.TryGetValue(item.Key, out var style)
                    && ReferenceEquals(style, item.Style) && style.Run == item.Run && style.Paragraph == item.Paragraph
                    && style.Paragraph.TabStops.SequenceEqual(item.Tabs))
                && source.DefaultRun == defaultRun && source.DefaultParagraph == defaultParagraph
                && source.DefaultParagraph.TabStops.SequenceEqual(defaultTabs) && source.Theme == theme;
            bool Current() => ReferenceEquals(binding, _caretBindingIdentity)
                && ReferenceEquals(source, _doc) && ReferenceEquals(owner, _openDocumentSession)
                && _documentViewLease?.IsCurrent == true && generation == _clipboardModelGeneration
                && owner.GetCommittedState() == state && CatalogCurrent() && targetIsCurrent();

            // Styles and theme dictionaries are mutable. A shell/model clone that shares them is
            // not a preview boundary. Snapshot once per gesture, not again on every gallery hover.
            DocumentView? surface = null;
            try
            {
                var snapshot = CreateDrawingPreviewSnapshot(source, out var mapping);
                if (!Current() || snapshot.Blocks.Count != source.Blocks.Count
                    || source.Blocks.Where((block, index) => block.GetType() != snapshot.Blocks[index].GetType()).Any())
                    return false;
                surface = new DocumentView(_customDictionary) { Focusable = false, IsHitTestVisible = false };
                surface.LoadDocument(snapshot);
                CopyDrawingPreviewPresentation(surface);
                if (!Current()) { surface.Dispose(); return false; }
                _drawingPreview = new DrawingPreviewProjection(family, surface, Current, target, mapping);
            }
            catch (Exception error) when (error is InvalidDataException or NotSupportedException or ArgumentException or InvalidOperationException)
            {
                surface?.Dispose();
                // Unsupported snapshot/target: decline hover, leaving the canonical command available.
                return false;
            }
        }
        _invalidatedDrawingPreview = null;
        var preview = _drawingPreview!;
        if (!apply(preview.Surface) || !preview.IsCurrent())
        {
            DropDrawingPreview(invalidated: true);
            return false;
        }
        preview.Surface.ClearBitmapCache();
        preview.Surface.InvalidateLayoutAndVisual();
        InvalidateMeasure(); InvalidateVisual();
        return true;
    }

    private void CopyDrawingPreviewPresentation(DocumentView surface)
    {
        var layoutChanged = surface._viewMode != _viewMode || surface._viewDepthLayout != _viewDepthLayout
            || surface._showParagraphMarks != _showParagraphMarks || surface._showRuler != _showRuler
            || surface._showGridlines != _showGridlines || surface._showTableGridlines != _showTableGridlines
            || surface._reviewDisplayState != _reviewDisplayState || surface.ShowMarkupBalloons != ShowMarkupBalloons
            || surface._noteDraftDisplayContext?.Kind != _noteDraftDisplayContext?.Kind
            || surface._noteDraftDisplayContext?.Number != _noteDraftDisplayContext?.Number;
        surface._viewMode = _viewMode;
        surface._viewDepthLayout = _viewDepthLayout;
        surface._viewBackgroundColorHex = _viewBackgroundColorHex;
        surface._showParagraphMarks = _showParagraphMarks;
        surface._showGridlines = _showGridlines;
        surface._showTableGridlines = _showTableGridlines;
        surface._showRuler = _showRuler;
        surface._noteDraftDisplayContext = _noteDraftDisplayContext is { } note
            ? new NoteDraftDisplayContext(surface._doc, note.Kind, note.Number) : null;
        surface._reviewDisplayState = _reviewDisplayState;
        surface.ShowMarkupBalloons = ShowMarkupBalloons;
        var outlineChanged = false;
        for (var index = 0; index < _doc.Blocks.Count; index++)
        {
            var collapsed = _outlineCollapse.IsCollapsed(index);
            if (collapsed == surface._outlineCollapse.IsCollapsed(index)) continue;
            if (collapsed) surface._outlineCollapse.Collapse(surface._doc, index);
            else surface._outlineCollapse.Expand(index);
            outlineChanged = true;
        }
        if (layoutChanged || outlineChanged) surface.InvalidateLayoutAndVisual();
    }

    private DrawingPreviewProjection? CurrentDrawingPreview()
    {
        if (_drawingPreview is not { } preview) return null;
        if (!preview.IsCurrent()) { DropDrawingPreview(invalidated: true); return null; }
        CopyDrawingPreviewPresentation(preview.Surface);
        return preview;
    }

    private bool TryMeasureDrawingPreview(Size available, out Size desired)
    {
        desired = default;
        if (CurrentDrawingPreview() is not { } preview) return false;
        preview.Surface.Measure(available);
        if (!preview.IsCurrent()) { DropDrawingPreview(invalidated: true); return false; }
        desired = preview.Surface.DesiredSize;
        return true;
    }

    private bool TryRenderDrawingPreview(DrawingContext context)
    {
        if (CurrentDrawingPreview() is not { } preview) return false;
        var size = Bounds.Size;
        preview.Surface.Measure(new Size(size.Width > 0 ? size.Width : FallbackWidth, double.PositiveInfinity));
        preview.Surface.Arrange(new Rect(size));
        if (!preview.IsCurrent()) { DropDrawingPreview(invalidated: true); return false; }
        var drawing = new DrawingGroup();
        using (var buffer = drawing.Open()) preview.Surface.Render(buffer);
        if (!preview.IsCurrent()) { DropDrawingPreview(invalidated: true); return false; }
        drawing.Draw(context);
        // Drawing callbacks can reenter. Retire a stale projection before the next layout/input pass.
        if (!preview.IsCurrent()) DropDrawingPreview(invalidated: true);
        return true;
    }

    private bool TakeDrawingPreviewTarget(DrawingPreviewFamily family, out object? target)
    {
        target = null;
        if (_drawingPreview is { } preview && preview.Family == family)
        {
            var current = preview.IsCurrent();
            if (current) target = preview.Target;
            DropDrawingPreview();
            _invalidatedDrawingPreview = null;
            return current;
        }
        if (_invalidatedDrawingPreview == family)
        {
            _invalidatedDrawingPreview = null;
            return false;
        }
        DropDrawingPreview();
        return true; // direct command without a hover
    }

    private static NamedStyleApplicationTarget CopyPreviewTarget(NamedStyleApplicationTarget target) =>
        new(target.TextRanges.ToArray(), target.ParagraphIndices.ToArray(),
            target.HasTextSelection, target.CanApplyCharacterFormatting);

    private bool PreviewParagraphOnDrawingSurface(string styleId, NamedStyleTarget? intent = null)
    {
        var target = _drawingPreview is { Family: DrawingPreviewFamily.Paragraph, Target: NamedStyleTarget captured }
            ? captured : intent ?? CaptureNamedStyleTarget();
        if (target is null || !CanApplyNamedStyle(target, styleId)) return false;
        return PreviewOnDrawingSurface(DrawingPreviewFamily.Paragraph, target, () => IsNamedStyleTargetCurrent(target),
            surface => ApplyNamedStyleOnDrawingClone(surface, _drawingPreview!.Mapping, target, styleId));
    }

    private void CommitParagraphOnDrawingSurface(string styleId)
    {
        if (!TakeDrawingPreviewTarget(DrawingPreviewFamily.Paragraph, out var captured)) return;
        var target = captured as NamedStyleTarget ?? CaptureNamedStyleTarget();
        if (target is not null) ApplyNamedStyle(target, styleId);
    }

    private bool PreviewTableOnDrawingSurface(DocumentTableStyle style)
    {
        var target = _drawingPreview is { Family: DrawingPreviewFamily.Table, Target: DocumentTableCellAddress captured }
            ? captured : CurrentTableStyleTarget();
        if (target is not { } address || address.BlockIndex < 0 || address.BlockIndex >= _doc.Blocks.Count
            || _doc.Blocks[address.BlockIndex] is not Table table) return false;
        bool Current() => address.BlockIndex < _doc.Blocks.Count
            && ReferenceEquals(_doc.Blocks[address.BlockIndex], table);
        return PreviewOnDrawingSurface(DrawingPreviewFamily.Table, address, Current,
            surface => surface.TableStylePreviews.Preview(address, style));
    }

    private bool PreviewObjectOnDrawingSurface(DrawingPreviewFamily family,
        Func<DocumentView, DocumentObjectTarget, bool> apply)
    {
        var target = _drawingPreview is { } preview && preview.Family == family
            && preview.Target is DocumentObjectTarget captured ? captured
            : family == DrawingPreviewFamily.Chart ? CurrentChartTarget() : CurrentSmartArtTarget();
        if (target is not { } address) return false;
        address = address with { ChildPath = address.ChildPath?.ToArray() };
        object? Resolve(DocumentView view) => family == DrawingPreviewFamily.Chart
            ? view.ObjectEdits.ResolveChart(address) : view.ObjectEdits.ResolveSmartArt(address);
        var original = Resolve(this);
        if (original is null) return false;
        bool Current() => ReferenceEquals(original, Resolve(this));
        return PreviewOnDrawingSurface(family, address, Current,
            surface => Resolve(surface) is not null && apply(surface, address));
    }

    private void PreviewDesignOnDrawingSurface(Action<DocumentView> apply) =>
        PreviewOnDrawingSurface(DrawingPreviewFamily.Design, null, static () => true,
            surface => { apply(surface); return true; });

    private bool PrepareDesignCommit() => !_hasOpenDocumentBinding
        || TakeDrawingPreviewTarget(DrawingPreviewFamily.Design, out _);

}
