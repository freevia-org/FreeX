using Avalonia;
using Avalonia.Media;
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Ribbon;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    public readonly record struct HeaderFooterShapeQuad(Point TopLeft, Point TopRight, Point BottomRight, Point BottomLeft);
    /// <summary>Rect remains the query AABB; Quad retains the exact transformed painted cell.</summary>
    public readonly record struct HeaderFooterShapeCaretStop(int ParagraphIndex, int RunIndex, int Offset, Rect Rect)
    { public HeaderFooterShapeQuad Quad { get; init; } public int LineIndex { get; init; } }
    public readonly record struct HeaderFooterShapeGlyph(int ParagraphIndex, int RunIndex, int Offset, char Character, Rect Rect)
    { public HeaderFooterShapeQuad Quad { get; init; } public int LineIndex { get; init; } }

    /// <summary>
    /// One physical display occurrence, independent of the canonical source attachment and BODY indices.
    /// Geometry is copied; no mutable layout cache, renderer, or editing authority is exported.
    /// </summary>
    public sealed class HeaderFooterShapeRenderInstance
    {
        internal HeaderFooterShapeRenderInstance(ShapeTextSourceTarget source, int page, int displaySection,
            StoryHeaderFooterSlot slot, Rect bounds, Rect clip, IEnumerable<Point> textClipCorners,
            IEnumerable<HeaderFooterShapeCaretStop> stops, IEnumerable<HeaderFooterShapeGlyph> glyphs,
            object binding)
        {
            SourceTarget = source; PhysicalPageIndex = page; DisplaySectionIndex = displaySection; Slot = slot;
            Bounds = bounds; Clip = clip; TextClipCorners = Array.AsReadOnly(textClipCorners.ToArray());
            CaretStops = Array.AsReadOnly(stops.ToArray()); Glyphs = Array.AsReadOnly(glyphs.ToArray()); Binding = binding;
        }
        public ShapeTextSourceTarget SourceTarget { get; }
        public int PhysicalPageIndex { get; }
        public int DisplaySectionIndex { get; }
        public StoryHeaderFooterSlot Slot { get; }
        public Rect Bounds { get; }
        /// <summary>Actual projected page/table clip. Text also clips to TextClipCorners after transforms.</summary>
        public Rect Clip { get; }
        public IReadOnlyList<Point> TextClipCorners { get; }
        public IReadOnlyList<HeaderFooterShapeCaretStop> CaretStops { get; }
        public IReadOnlyList<HeaderFooterShapeGlyph> Glyphs { get; }
        internal object Binding { get; }
    }

    private sealed record HfDrawingAnchor(Paragraph Paragraph, Run Run, int RunIndex, HfTarget Target,
        int PageIndex, double FrameLeft, Shape? Shape, FreeW.Core.Model.DrawingGroup? Group,
        double Width, double Height, bool IsFloating);
    private sealed record HfShapePaint(FloatingShapeData? Shape, FloatingGroupData? Group, Rect Clip,
        bool BehindText, int ZOrder, IReadOnlyList<HeaderFooterShapeRenderInstance> Instances,
        HfDrawingAnchor Anchor);
    private readonly List<HfShapePaint> _headerFooterShapePaint = [];
    private IReadOnlyList<HeaderFooterShapeRenderInstance> _headerFooterShapeInstances = Array.Empty<HeaderFooterShapeRenderInstance>();

    private bool HeaderFooterShapeLayoutIsCurrent => _laidOutWidth > 0 && IsMeasureValid && IsArrangeValid;
    public IReadOnlyList<HeaderFooterShapeRenderInstance> HeaderFooterShapeRenderInstances =>
        HeaderFooterShapeLayoutIsCurrent ? _headerFooterShapeInstances : Array.Empty<HeaderFooterShapeRenderInstance>();

    public bool IsHeaderFooterShapeRenderInstanceCurrent(HeaderFooterShapeRenderInstance instance) =>
        HeaderFooterShapeLayoutIsCurrent && HeaderFooterShapeSourceIsCurrent(instance);

    // Export can materialize print geometry through Relayout without arranging a native control.
    // Source/binding currentness remains mandatory independently of visual layout validity.
    private bool HeaderFooterShapeSourceIsCurrent(HeaderFooterShapeRenderInstance instance) =>
        ReferenceEquals(instance.SourceTarget.Document, _doc)
        && ReferenceEquals(_doc, CommandSourceDocument)
        && ReferenceEquals(instance.Binding, _caretBindingIdentity)
        && (!_hasOpenDocumentBinding || _documentViewLease?.IsCurrent == true && IsSharedDocumentBindingCurrent)
        && (!HasBoundHistory || IsBoundHistoryCurrent)
        && _headerFooterShapeInstances.Any(current => ReferenceEquals(current, instance))
        && instance.SourceTarget.IsCurrent;

    public bool TryGetHeaderFooterShapeRenderInstance(ShapeTextSourceTarget source, int physicalPageIndex,
        out HeaderFooterShapeRenderInstance instance)
    {
        instance = null!;
        if (!source.IsCurrent || !ReferenceEquals(source.Document, _doc)) return false;
        var matches = _headerFooterShapeInstances.Where(item => item.PhysicalPageIndex == physicalPageIndex
            && ReferenceEquals(item.SourceTarget.Document, source.Document)
            && ReferenceEquals(item.SourceTarget.AnchorParagraph, source.AnchorParagraph)
            && ReferenceEquals(item.SourceTarget.AnchorRun, source.AnchorRun)
            && ReferenceEquals(item.SourceTarget.Shape, source.Shape)
            && item.SourceTarget.ChildPath.SequenceEqual(source.ChildPath)).Take(2).ToArray();
        if (matches.Length != 1 || !IsHeaderFooterShapeRenderInstanceCurrent(matches[0])) return false;
        instance = matches[0]; return true;
    }

    private void ClearHeaderFooterShapes()
    {
        _headerFooterShapePaint.Clear();
        _headerFooterShapeInstances = Array.Empty<HeaderFooterShapeRenderInstance>();
    }

    private HfDrawingAnchor? CreateHeaderFooterDrawing(Run run, Paragraph paragraph, HfTarget? target,
        int runIndex, int pageIndex, double frameLeft)
    {
        if (target is null || run.Shape is null && run.DrawingGroup is null) return null;
        var shape = run.Shape;
        var group = run.DrawingGroup;
        // Group runs are always floating in the model, including its legacy null-placement fallback.
        var floating = group is not null || shape!.IsFloating;
        var widthPt = group?.WidthPt ?? shape!.WidthPt;
        var heightPt = group?.HeightPt ?? shape!.HeightPt;
        var width = (widthPt > 0 ? widthPt : 120) * PxPerPoint;
        var height = (heightPt > 0 ? heightPt : 80) * PxPerPoint;
        return new(paragraph, run, runIndex, target.Value, pageIndex, frameLeft, shape, group, width, height, floating);
    }

    // Materialize only the final items: ordered/table-local Y, footer shifts and projected page flow
    // have already been applied. Reservation passes never publish visual instances or BODY stops.
    private void BuildHeaderFooterShapes()
    {
        ClearHeaderFooterShapes();
        if (_viewMode != DocumentViewMode.PrintLayout) return;
        var instances = new List<HeaderFooterShapeRenderInstance>();
        foreach (var item in _headerFooterItems)
        {
            if (item.Drawing is not { } anchor || anchor.PageIndex < 0 || anchor.PageIndex >= _pageCount
                || !ReferenceEquals(anchor.Paragraph.Runs.ElementAtOrDefault(anchor.RunIndex), anchor.Run)
                || !ReferenceEquals(anchor.Run.Shape, anchor.Shape) || !ReferenceEquals(anchor.Run.DrawingGroup, anchor.Group)) continue;
            var pageLeft = _surfacePlan.RenderedPageLeftDip(anchor.PageIndex);
            var pageTop = _surfacePlan.RenderedPageTopDip(anchor.PageIndex);
            var clip = new Rect(pageLeft, pageTop, _surfacePlan.PageWidthDip, _surfacePlan.PageHeightDip);
            if (_headerFooterTableClips.TryGetValue(item, out var tableClip)) clip = clip.Intersect(tableClip);
            var placement = anchor.Group?.Placement ?? anchor.Shape?.Placement;
            var x = item.X; var y = item.Y;
            if (anchor.IsFloating && placement is not null)
            {
                // Page and margin frames are explicit physical-page coordinates; paragraph/column
                // frames use the real final HF anchor, including authored cell placement.
                x = placement.HorizontalAnchor switch
                {
                    HorizontalAnchor.Page => pageLeft,
                    HorizontalAnchor.Margin => pageLeft + _surfacePlan.ContentLeftDip - _surfacePlan.PageLeftDip,
                    _ => pageLeft + anchor.FrameLeft - _surfacePlan.PageLeftDip,
                };
                y = placement.VerticalAnchor switch
                {
                    VerticalAnchor.Page => pageTop,
                    VerticalAnchor.Margin => pageTop + _surfacePlan.MarginTopDip,
                    _ => item.Y,
                };
                x += placement.HorizontalOffsetPt * PxPerPoint;
                y += placement.VerticalOffsetPt * PxPerPoint;
            }
            var rect = new Rect(x, y, anchor.Width, anchor.Height);
            if (!FiniteRect(rect) || !FiniteRect(clip)) continue;
            var behind = placement?.Wrapping == ImageWrapping.Behind;
            var zOrder = placement?.ZOrderIndex ?? 0;
            var kind = anchor.Group is null ? DocumentFloatingObjectKind.Shape : DocumentFloatingObjectKind.Group;
            var snapshot = new DocumentFloatingObjectSnapshot(kind, -1, -1, ToPlannerRect(rect), behind,
                zOrder, placement?.Wrapping ?? ImageWrapping.Inline,
                anchor.Group?.RotationAngle ?? anchor.Shape!.RotationAngle,
                anchor.Group?.FlipH ?? anchor.Shape!.FlipH, anchor.Group?.FlipV ?? anchor.Shape!.FlipV,
                placement?.WrapTextSide ?? FloatingWrapTextSide.BothSides);
            FloatingShapeData? shapeData = null; FloatingGroupData? groupData = null;
            var occurrence = new List<HeaderFooterShapeRenderInstance>();
            if (anchor.Group is { } group)
            {
                groupData = BuildFloatingGroupData(group, snapshot, publishBodyCaretStops: false);
                CollectHeaderFooterGroupInstances(anchor, groupData, clip, [], occurrence);
            }
            else if (anchor.Shape is { } shape)
            {
                shapeData = BuildFloatingShapeData(DrawingObjectVisualPlanner.BuildVisualPlan(shape, snapshot));
                shapeData.Model = shape;
                shapeData.TextLayout = BuildFloatingShapeTextLayout(shapeData, rect);
                AddHeaderFooterShapeInstance(anchor, shapeData, clip, [], occurrence);
            }
            if (occurrence.Count == 0) continue;
            var copied = Array.AsReadOnly(occurrence.ToArray());
            _headerFooterShapePaint.Add(new(shapeData, groupData, clip, behind, zOrder, copied, anchor));
            instances.AddRange(occurrence);
        }
        _headerFooterShapeInstances = Array.AsReadOnly(instances.ToArray());
    }

    private void CollectHeaderFooterGroupInstances(HfDrawingAnchor anchor, FloatingGroupData group, Rect clip,
        IReadOnlyList<DocumentFloatTransform> ancestors, List<HeaderFooterShapeRenderInstance> instances)
    {
        var parents = new[] { ToGroupTransform(group) }.Concat(ancestors).ToArray();
        foreach (var child in group.Children)
        {
            if (child.Group is { } nested) CollectHeaderFooterGroupInstances(anchor, nested, clip, parents, instances);
            else if (child.Shape is { } shape) AddHeaderFooterShapeInstance(anchor, shape, clip, parents, instances);
        }
    }

    private void AddHeaderFooterShapeInstance(HfDrawingAnchor anchor, FloatingShapeData shape, Rect clip,
        IReadOnlyList<DocumentFloatTransform> parents, List<HeaderFooterShapeRenderInstance> instances)
    {
        if (shape.Model is null) return;
        var slot = HeaderFooterShapeSlot(anchor.Target.Slot);
        ShapeTextSourceTarget source;
        try
        {
            source = ShapeTextSourceTarget.ForHeaderFooter(_doc, anchor.Target.SectionIndex,
                anchor.Target.UseFinalSectionStore, slot, anchor.Target.ParaIdx,
                anchor.Paragraph, anchor.RunIndex, shape.ChildPath?.ToArray() ?? []);
        }
        catch (InvalidOperationException) { return; } // A stale/ambiguous source is never substituted by a BODY index.
        if (!ReferenceEquals(source.Shape, shape.Model) || !source.IsCurrent) return;
        Point ShapePoint(Point point)
        {
            var transformed = DocumentViewLayoutPlanner.TransformPointThroughGroupChain(ToPlannerPoint(point),
                ToPlannerRect(shape.Rect), shape.RotationAngle, shape.FlipH, shape.FlipV, parents);
            return new Point(transformed.XDip, transformed.YDip);
        }
        Point TextPoint(Point point)
        {
            var radians = shape.TextDirection == ShapeTextDirection.Rotate90 ? Math.PI / 2
                : shape.TextDirection == ShapeTextDirection.Rotate270 ? -Math.PI / 2 : 0;
            return ShapePoint(RotateAround(point, shape.Rect.Center, radians));
        }
        var corners = RectCorners(shape.Rect).Select(ShapePoint).ToArray();
        var bounds = EnclosingRect(corners);
        var stops = new List<HeaderFooterShapeCaretStop>();
        var glyphs = new List<HeaderFooterShapeGlyph>();
        if (shape.TextLayout is { } layout)
        {
            var origin = ShapeTextLayoutOrigin(shape.Rect, layout);
            foreach (var stop in layout.CaretStops)
            {
                var raw = new Rect(origin.X + stop.X, origin.Y + stop.Y, 1.5, stop.Height);
                var points = RectCorners(raw).Select(TextPoint).ToArray();
                stops.Add(new(stop.ParagraphIndex, stop.RunIndex, stop.Offset, EnclosingRect(points))
                    { Quad = new(points[0], points[1], points[2], points[3]), LineIndex = stop.LineIndex });
            }
            foreach (var glyph in layout.Glyphs)
            {
                var raw = new Rect(origin.X + glyph.X, origin.Y + glyph.Y, glyph.Width, glyph.Height);
                var points = RectCorners(raw).Select(TextPoint).ToArray();
                glyphs.Add(new(glyph.ParagraphIndex, glyph.RunIndex, glyph.Offset, glyph.Character, EnclosingRect(points))
                    { Quad = new(points[0], points[1], points[2], points[3]), LineIndex = glyph.LineIndex });
            }
        }
        instances.Add(new(source, anchor.PageIndex, anchor.Target.DisplaySectionIndex, slot, bounds, clip,
            corners, stops, glyphs, _caretBindingIdentity));
    }

    private void DrawHeaderFooterShapes(DrawingContext context, bool behindText)
    {
        foreach (var item in _headerFooterShapePaint.Where(item => item.BehindText == behindText).OrderBy(item => item.ZOrder))
        {
            if (!item.Instances.All(IsHeaderFooterShapeRenderInstanceCurrent)) continue;
            using var clip = context.PushClip(item.Clip);
            if (item.Shape is { } shape) DrawFloatingShape(context, shape, bodyInteraction: false);
            else if (item.Group is { } group) DrawFloatingGroup(context, group, bodyInteraction: false);
        }
    }

    private static StoryHeaderFooterSlot HeaderFooterShapeSlot(HeaderFooterSlotKind slot) => slot switch
    {
        HeaderFooterSlotKind.Header => StoryHeaderFooterSlot.Header,
        HeaderFooterSlotKind.Footer => StoryHeaderFooterSlot.Footer,
        HeaderFooterSlotKind.EvenHeader => StoryHeaderFooterSlot.EvenHeader,
        HeaderFooterSlotKind.EvenFooter => StoryHeaderFooterSlot.EvenFooter,
        HeaderFooterSlotKind.FirstHeader => StoryHeaderFooterSlot.FirstHeader,
        HeaderFooterSlotKind.FirstFooter => StoryHeaderFooterSlot.FirstFooter,
        _ => throw new ArgumentOutOfRangeException(nameof(slot)),
    };
    private static IEnumerable<Point> RectCorners(Rect rect) => [rect.TopLeft, rect.TopRight, rect.BottomRight, rect.BottomLeft];
    private static Rect EnclosingRect(IEnumerable<Point> points)
    {
        var copy = points.ToArray();
        var left = copy.Min(point => point.X); var top = copy.Min(point => point.Y);
        return new Rect(left, top, copy.Max(point => point.X) - left, copy.Max(point => point.Y) - top);
    }
    private static bool FiniteRect(Rect rect) => double.IsFinite(rect.X) && double.IsFinite(rect.Y)
        && double.IsFinite(rect.Width) && double.IsFinite(rect.Height) && rect.Width > 0 && rect.Height > 0;
}
