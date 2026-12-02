using System.Collections.Immutable;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Free.Shared.Pdf;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private readonly record struct BodyPdfPaintedStroke(double Left, double Right, double Y,
        double Thickness, PdfColor Color);
    private readonly record struct BodyPdfPaintedOwner(int Start, int End,
        ImmutableArray<BodyPdfPaintedStroke> Strokes);

    private readonly record struct RetainedPdfPaintedStroke(double Left, double Right, double Y,
        double Thickness, PdfColor Color);
    private readonly record struct RetainedPdfPaintedOwner(int Start, int End,
        ImmutableArray<RetainedPdfPaintedStroke> Strokes);

    private sealed class RetainedPdfDecorationOwner(int start, int end)
    {
        internal int Start { get; } = start;
        internal int End { get; } = end;
        internal bool Painted { get; set; }
        internal List<RetainedPdfPaintedStroke> Strokes { get; } = [];
    }

    // This accepts only the pinned retained TextLine painter, not arbitrary zero-height paths.
    // Match exact GlyphRun references while their line/cache/font scope is alive; only copied
    // scalar geometry and UTF-16 owner ranges escape, never drawings or platform objects.
    private static bool TryCopyBodyPdfDecorations(BodyTextLine item, Point origin,
        out ImmutableArray<BodyPdfPaintedOwner> owners, out string unsupported)
    {
        // Preserve the body caller and its span-association contract. The generic capture
        // contains no body/cell address and returns only owned scalar/source-range copies.
        if (!TryCopyRetainedPdfDecorations(item.Line, origin, out var retained, out unsupported))
        {
            owners = [];
            return false;
        }
        owners = retained.Select(owner => new BodyPdfPaintedOwner(owner.Start, owner.End,
            owner.Strokes.Select(stroke => new BodyPdfPaintedStroke(stroke.Left, stroke.Right,
                stroke.Y, stroke.Thickness, stroke.Color)).ToImmutableArray())).ToImmutableArray();
        return true;
    }

    private static bool TryCopyRetainedPdfDecorations(TextLine line, Point origin,
        out ImmutableArray<RetainedPdfPaintedOwner> owners, out string unsupported)
    {
        var known = new Dictionary<GlyphRun, RetainedPdfDecorationOwner>(ReferenceEqualityComparer.Instance);
        var position = line.FirstTextSourceIndex;
        foreach (var run in line.TextRuns)
        {
            if (run is ShapedTextRun shaped && !known.TryAdd(shaped.GlyphRun, new(position, position + run.Length)))
            {
                owners = []; unsupported = "A retained glyph run has ambiguous source ownership.";
                return false;
            }
            position += run.Length;
        }
        var drawing = new DrawingGroup();
        using (var context = drawing.Open()) line.Draw(context, origin);
        var painted = new List<RetainedPdfDecorationOwner>();
        RetainedPdfDecorationOwner? current = null;
        string? failure = null;
        if (!Visit(drawing, Matrix.Identity))
        {
            owners = []; unsupported = failure ?? "Unknown retained text drawing state.";
            return false;
        }
        owners = painted.Select(owner => new RetainedPdfPaintedOwner(owner.Start, owner.End,
            owner.Strokes.ToImmutableArray())).ToImmutableArray();
        unsupported = "";
        return true;

        bool Reject(string reason) { failure = reason; return false; }

        bool Visit(DrawingGroup group, Matrix parent)
        {
            var transform = (group.Transform?.Value ?? Matrix.Identity) * parent;
            if (!IsTranslation(transform) || group.Opacity != 1 || group.OpacityMask is not null
                || group.Effect is not null || group.ClipGeometry is not null)
                return Reject("Unsupported retained text transform, opacity, effect or clip.");
            foreach (var child in group.Children)
            {
                if (child is DrawingGroup nested)
                {
                    if (!Visit(nested, transform)) return false;
                }
                else if (child is GlyphRunDrawing { GlyphRun: { } glyph } text)
                {
                    if (glyph.GlyphInfos.Count == 0 || glyph.Characters.IsEmpty)
                        return Reject("Unexpected empty retained glyph drawing.");
                    if (!known.TryGetValue(glyph, out var owner) || owner.Painted || !OpaqueSolid(text.Foreground))
                        return Reject("Unrecognized, repeated or nonopaque retained glyph drawing.");
                    owner.Painted = true;
                    current = owner;
                    painted.Add(owner);
                }
                else if (child is GeometryDrawing { Geometry: { } geometry, Brush: null, Pen: { } pen })
                {
                    if (current is null || !OpaqueSolid(pen.Brush) || pen.LineCap != PenLineCap.Flat
                        || (pen.DashStyle?.Dashes?.Count ?? 0) != 0
                        || pen.DashStyle is { Offset: not 0 } || !double.IsFinite(pen.Thickness) || pen.Thickness <= 0
                        || geometry.Transform is { } geometryTransform && !IsTranslation(geometryTransform.Value))
                        return Reject("Unsupported retained decoration pen or ownership.");
                    // Bounds already includes Geometry.Transform. Do not apply it twice, and
                    // do not use IsEmpty: a valid horizontal centerline has zero height.
                    var bounds = geometry.Bounds;
                    if (!double.IsFinite(bounds.X) || !double.IsFinite(bounds.Y)
                        || !double.IsFinite(bounds.Width) || bounds.Width < 0 || bounds.Height != 0)
                        return Reject("Unsupported retained decoration geometry.");
                    var left = bounds.TopLeft.Transform(transform);
                    var right = bounds.TopRight.Transform(transform);
                    if (!double.IsFinite(left.X) || !double.IsFinite(left.Y) || !double.IsFinite(right.X))
                        return Reject("Nonfinite retained decoration coordinates.");
                    // A nonempty zero-advance run can paint a flat-cap p1==p2 line.
                    // It is a no-op, not an unsupported pen, and its glyph owner remains.
                    if (bounds.Width == 0) continue;
                    var color = ((ISolidColorBrush)pen.Brush!).Color;
                    current.Strokes.Add(new(left.X, right.X, left.Y, pen.Thickness,
                        new PdfColor(color.R, color.G, color.B)));
                }
                else return Reject("Unsupported retained text drawing primitive.");
            }
            return true;
        }

        static bool OpaqueSolid(IBrush? brush) =>
            brush is ISolidColorBrush { Opacity: 1, Color: { A: 255 } };

        static bool IsTranslation(Matrix transform) => transform.M11 == 1 && transform.M22 == 1
            && transform.M12 == 0 && transform.M21 == 0 && transform.M13 == 0 && transform.M23 == 0 && transform.M33 == 1
            && double.IsFinite(transform.M31) && double.IsFinite(transform.M32);
    }

    private static bool TryAssociateBodyPdfDecorations(BodyPdfSpan[] spans,
        ImmutableArray<BodyPdfPaintedOwner> owners, out Dictionary<int, ImmutableArray<BodyPdfPaintedStroke>> afterSpan)
    {
        var result = new Dictionary<int, ImmutableArray<BodyPdfPaintedStroke>>();
        var next = 0;
        var current = -1;
        var lastSpan = -1;
        for (var index = 0; index < spans.Length; index++)
        {
            var ownerIndex = -1;
            for (var candidate = 0; candidate < owners.Length; candidate++)
                if (spans[index].Start >= owners[candidate].Start && spans[index].Start < owners[candidate].End)
                {
                    if (spans[index].Text.Length > owners[candidate].End - spans[index].Start)
                    { afterSpan = []; return false; }
                    ownerIndex = candidate;
                    break;
                }
            if (ownerIndex < 0)
            {
                // Preserve existing invisible line-ending text transport without inventing
                // a glyph owner or decoration for a run the actual painter did not draw.
                if (spans[index].Text.All(IsBodySoftLineBreak)) continue;
                afterSpan = []; return false;
            }
            if (ownerIndex != current)
            {
                if (ownerIndex != next) { afterSpan = []; return false; }
                if (current >= 0) result.Add(lastSpan, owners[current].Strokes);
                current = ownerIndex;
                next++;
            }
            lastSpan = index;
        }
        if (next != owners.Length) { afterSpan = []; return false; }
        if (current >= 0) result.Add(lastSpan, owners[current].Strokes);
        afterSpan = result;
        return true;
    }
}
