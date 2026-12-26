using Free.Shared.Drawing;
using FreeP.Core.Model;

namespace FreeP.App.Compositor;

/// <summary>
/// Hit-tests a slide-space point against the shapes on a slide, honouring z-order
/// (topmost shape wins).
///
/// This type is framework-free so it can be unit-tested without STA or a live window.
/// It works in slide DIP coordinates; callers convert screen to slide with
/// <see cref="SlideTransformCore"/> before calling.
///
/// This shared implementation is used by both the WPF and Avalonia renderers.
/// </summary>
public static class ShapeHitTester
{
    /// <summary>
    /// Returns the child-index path for a shape id. The first index addresses the slide's
    /// top-level shape list; subsequent indexes address group children.
    /// </summary>
    public static IReadOnlyList<int>? FindShapePath(Slide slide, uint shapeId)
    {
        ArgumentNullException.ThrowIfNull(slide);
        var path = new List<int>();
        return TryFindShapePath(slide.Shapes, shapeId, path) ? path.ToArray() : null;
    }

    /// <summary>
    /// Returns <paramref name="shape"/> as it is actually placed on the slide -- with every
    /// enclosing group's transform composed in, the same way <see cref="SlideCompositor"/> composes
    /// it for rendering. For a top-level shape this is the shape itself.
    /// <para>
    /// r170: round 169 shared the group transform with hit-testing and stopped there, so a rotated
    /// group's child was clickable where it renders but its SELECTION OUTLINE and drag/resize start
    /// bounds still came from the authored position -- the frame appeared away from the shape. Every
    /// consumer of a shape's on-screen geometry needs the placed form, not just the two that have
    /// been fixed one at a time.
    /// </para>
    /// </summary>
    public static SlideShape ResolvePlacedShape(Slide slide, SlideShape shape)
    {
        ArgumentNullException.ThrowIfNull(slide);
        ArgumentNullException.ThrowIfNull(shape);

        var path = FindShapePath(slide, shape.Id);
        if (path is null || path.Count < 2)
            return shape;

        IReadOnlyList<SlideShape> level = slide.Shapes;
        SlideShape placed = level[path[0]];
        for (var i = 1; i < path.Count; i++)
        {
            var raw = level[path[i - 1]];
            level = raw.Children;
            if (path[i] < 0 || path[i] >= level.Count)
                return shape;

            placed = SlideCompositor.TransformGroupChild(placed, level[path[i]]);
        }

        return placed;
    }

    /// <summary>Resolves a previously captured slide/group child path.</summary>
    public static SlideShape? ResolveShapePath(Slide slide, IReadOnlyList<int> path)
    {
        ArgumentNullException.ThrowIfNull(slide);
        ArgumentNullException.ThrowIfNull(path);
        if (path.Count == 0)
            return null;

        IReadOnlyList<SlideShape> shapes = slide.Shapes;
        SlideShape? current = null;
        foreach (var index in path)
        {
            if (index < 0 || index >= shapes.Count)
                return null;

            current = shapes[index];
            shapes = current.Children;
        }

        return current;
    }

    /// <summary>Finds a shape and its shared slide/group child path in one traversal.</summary>
    public static bool TryFindShape(
        Slide slide,
        uint shapeId,
        out SlideShape? shape,
        out IReadOnlyList<int>? path)
    {
        ArgumentNullException.ThrowIfNull(slide);
        var indexes = new List<int>();
        if (TryFindShape(slide.Shapes, shapeId, indexes, out shape))
        {
            path = indexes.ToArray();
            return true;
        }

        path = null;
        shape = null;
        return false;
    }

    /// <summary>
    /// Returns the id of the topmost shape whose axis-aligned bounding box contains
    /// <paramref name="slidePtX"/>,<paramref name="slidePtY"/> (slide DIP coords), or null if none.
    /// Z-order: the last shape in the list is topmost (painter order = back-to-front).
    /// </summary>
    public static uint? HitTest(
        Slide slide,
        Presentation presentation,
        double slidePtX,
        double slidePtY)
    {
        var point = new LayoutPoint(slidePtX, slidePtY);
        for (var i = slide.Shapes.Count - 1; i >= 0; i--)
        {
            var shape = slide.Shapes[i];
            // A hidden shape (Selection Pane eye-icon toggle) is never drawn - see
            // SlideCompositor.ComposeShape's `if (shape.IsHidden) return;` guard, which also
            // skips composing the shape's children. Hit-testing must skip it (and its subtree)
            // the same way, or an invisible shape silently steals clicks meant for whatever is
            // actually visible underneath it.
            if (IsHiddenForHitTest(shape))
                continue;

            var childHit = HitTestChildren(shape, shape.Children, slide, presentation, point);
            if (childHit.HasValue)
                return childHit;

            var bounds = GetShapeBoundsDip(shape, slide, presentation).ToLayoutRect();
            if (DrawingBoundsHitTester.Contains(bounds, point, shape.RotationDeg))
                return shape.Id;
        }

        return null;
    }

    /// <summary>
    /// Finds a shape by id, including descendants of grouped shapes.
    /// Group children use the same absolute slide coordinate space as their parent.
    /// </summary>
    public static SlideShape? FindShape(Slide slide, uint shapeId)
    {
        ArgumentNullException.ThrowIfNull(slide);
        return TryFindShape(slide, shapeId, out var shape, out _) ? shape : null;
    }

    /// <summary>
    /// Returns all shape ids whose bounding boxes intersect the given marquee rectangle (slide DIP coords).
    /// Result is in z-order (back-to-front).
    /// </summary>
    public static IReadOnlyList<uint> MarqueeHitTest(
        Slide slide,
        Presentation presentation,
        double left,
        double top,
        double right,
        double bottom)
    {
        var marquee = DrawingObjectInteractionPlanner.NormalizeRect(left, top, right, bottom);
        var result = new List<uint>();
        foreach (var shape in slide.Shapes)
        {
            // Same rationale as HitTest: a hidden shape is never rendered, so a drag-select
            // marquee must not pick it up either.
            if (IsHiddenForHitTest(shape))
                continue;

            if (DrawingObjectInteractionPlanner.Intersects(
                GetShapeBoundsDip(shape, slide, presentation).ToLayoutRect(),
                marquee))
            {
                result.Add(shape.Id);
            }
        }

        return result;
    }

    /// <summary>
    /// Returns the axis-aligned bounding box of a shape in slide DIP coords,
    /// respecting placeholder inheritance (uses OffsetX/Y/ExtentCx/Cy; groups use child union).
    /// Does NOT apply rotation (uses AABB for simplicity - good enough for hit-testing).
    /// </summary>
    public static ShapeBoundsDip GetShapeBoundsDip(SlideShape shape, Slide slide, Presentation presentation)
    {
        var anchor = PlaceholderResolver.ResolveAnchor(shape, slide, presentation);
        return new ShapeBoundsDip(
            DrawingMlCoordinateUnits.EmuToPixels(anchor.OffsetXEmu),
            DrawingMlCoordinateUnits.EmuToPixels(anchor.OffsetYEmu),
            DrawingMlCoordinateUnits.EmuToPixels(anchor.ExtentCxEmu),
            DrawingMlCoordinateUnits.EmuToPixels(anchor.ExtentCyEmu));
    }

    /// <summary>Returns bounds for a top-level or grouped-child shape id.</summary>
    public static ShapeBoundsDip? GetShapeBoundsDip(
        Slide slide,
        Presentation presentation,
        uint shapeId)
    {
        var shape = FindShape(slide, shapeId);
        return shape is null ? null : GetShapeBoundsDip(shape, slide, presentation);
    }

    /// <summary>
    /// r169: <paramref name="parent"/> is the group these children belong to, and each child is put
    /// through <see cref="SlideCompositor.TransformGroupChild"/> before being tested -- the same
    /// transform the renderer applies. Round 168 fixed rotation for a rotated group's children in the
    /// compositor only, so a child rendered at its rotated position while still being clickable at
    /// its authored one: clicking where the child visibly was selected the group instead. The
    /// transformed child is also what recursion descends into, so a rotated group inside a rotated
    /// group composes the same way it draws.
    /// </summary>
    private static uint? HitTestChildren(
        SlideShape parent,
        IReadOnlyList<SlideShape> children,
        Slide slide,
        Presentation presentation,
        LayoutPoint point)
    {
        for (var i = children.Count - 1; i >= 0; i--)
        {
            var child = children[i];
            if (IsHiddenForHitTest(child))
                continue;

            var placed = SlideCompositor.TransformGroupChild(parent, child);

            var descendantHit = HitTestChildren(placed, placed.Children, slide, presentation, point);
            if (descendantHit.HasValue)
                return descendantHit;

            if (DrawingBoundsHitTester.Contains(
                    GetShapeBoundsDip(placed, slide, presentation).ToLayoutRect(),
                    point,
                    placed.RotationDeg))
            {
                return child.Id;
            }
        }

        return null;
    }

    /// <summary>
    /// R164: the full set of hide rules the renderer applies, so hit-testing and marquee selection
    /// agree with what is actually on the canvas. <see cref="SlideShape.IsHidden"/> was already
    /// honoured; the explicit-zero-extent placeholder rule (an <c>&lt;a:xfrm&gt;</c> with
    /// <c>&lt;a:ext cx="0" cy="0"/&gt;</c>, PowerPoint's way of suppressing an inherited placeholder
    /// without deleting it -- see <c>SlideCompositor.ComposeAutoShape</c>) was not, and mattered
    /// more here than a plain zero-extent shape would: <see cref="GetShapeBoundsDip"/> runs the
    /// shape through <see cref="PlaceholderResolver.ResolveAnchor"/>, which walks a zero-extent
    /// placeholder up to its layout/master and hands back that ancestor's full-size box. So an
    /// explicitly hidden placeholder had a large, invisible, fully clickable rectangle sitting at
    /// the inherited layout position, stealing clicks and marquee hits from the shapes under it.
    /// </summary>
    internal static bool IsHiddenForHitTest(SlideShape shape) =>
        shape.IsHidden ||
        (shape.HasExplicitZeroExtentTransform && shape.Placeholder is not null);

    private static SlideShape? FindShape(IEnumerable<SlideShape> shapes, uint shapeId)
    {
        foreach (var shape in shapes)
        {
            if (shape.Id == shapeId)
                return shape;

            if (shape.Children.Count > 0 && FindShape(shape.Children, shapeId) is { } child)
                return child;
        }

        return null;
    }

    private static bool TryFindShapePath(
        IReadOnlyList<SlideShape> shapes,
        uint shapeId,
        List<int> path)
    {
        for (var index = 0; index < shapes.Count; index++)
        {
            path.Add(index);
            if (shapes[index].Id == shapeId || TryFindShapePath(shapes[index].Children, shapeId, path))
                return true;
            path.RemoveAt(path.Count - 1);
        }

        return false;
    }

    private static bool TryFindShape(
        IReadOnlyList<SlideShape> shapes,
        uint shapeId,
        List<int> path,
        out SlideShape? shape)
    {
        for (var index = 0; index < shapes.Count; index++)
        {
            var candidate = shapes[index];
            path.Add(index);
            if (candidate.Id == shapeId)
            {
                shape = candidate;
                return true;
            }

            if (TryFindShape(candidate.Children, shapeId, path, out shape))
                return true;

            path.RemoveAt(path.Count - 1);
        }

        shape = null;
        return false;
    }

}

/// <summary>
/// Axis-aligned bounding box of a shape in slide DIP coordinates.
/// </summary>
public readonly struct ShapeBoundsDip
{
    public double Left { get; }
    public double Top { get; }
    public double Width { get; }
    public double Height { get; }

    public double Right => Left + Width;
    public double Bottom => Top + Height;

    public ShapeBoundsDip(double left, double top, double width, double height)
    {
        Left = left;
        Top = top;
        Width = width;
        Height = height;
    }

    public LayoutRect ToLayoutRect() => new(Left, Top, Width, Height);
}
