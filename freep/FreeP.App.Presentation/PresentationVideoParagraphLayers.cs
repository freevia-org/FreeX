using FreeP.Core.Model;
using Free.Shared.Drawing;

namespace FreeP.App.Compositor;

/// <summary>Inclusive, zero-based paragraph indices with visibility sampled by the video timeline.</summary>
public sealed record PresentationVideoParagraphRangeState(uint Start, uint End, double Opacity);

/// <summary>A full-layout text mask to render text-only, then composite at <see cref="Opacity"/>.</summary>
public sealed record PresentationVideoParagraphTextLayer(SlideShape Shape, double Opacity);

/// <summary>Render the body without text, followed by the text-only layers in order.</summary>
public sealed record PresentationVideoParagraphLayers(
    SlideShape Body, IReadOnlyList<PresentationVideoParagraphTextLayer> TextLayers);

/// <summary>
/// Separates paragraph visibility without reflowing or repositioning text. The caller owns
/// timeline evaluation and must supply one state per distinct range, not one per animation.
/// Reject mixed whole-shape/character/paragraph tracks before calling. Hosts must render the
/// body once without text and each layer with text-only drawing and group opacity, using the
/// same resolved layout and transform as the original shape. Null fill/outline on a layer
/// must not trigger inherited body drawing. Do not remove hidden paragraphs from layout.
/// </summary>
public static class PresentationVideoParagraphLayerPlanner
{
    /// <summary>Applies sampled visibility to the already resolved layout, preserving inherited styles.</summary>
    public static ResolvedTextLayout PlanTextLayout(Slide slide, DrawOp.Shape op,
        IReadOnlyList<PresentationVideoParagraphRangeState> ranges)
    {
        var matches = slide.Shapes.Where(s => s.Id == op.ShapeId).ToArray();
        if (matches.Length != 1 || op.Text is null)
            throw new InvalidOperationException($"Cannot resolve paragraph target {op.ShapeId}.");
        var opacities = PlanOpacities(matches[0], ranges);
        return op.Text.WithParagraphOpacities(opacities);
    }

    public static PresentationVideoParagraphLayers Plan(
        SlideShape shape, IReadOnlyList<PresentationVideoParagraphRangeState> ranges)
    {
        var opacities = PlanOpacities(shape, ranges);
        var bodyShape = SlideCloner.CloneShape(shape);
        bodyShape.TextBody = null;
        var layers = new List<PresentationVideoParagraphTextLayer>();
        var ordered = ranges.OrderBy(r => r.Start).ToArray();
        bool Covered(int index) => ordered.Any(r => r.Start <= (uint)index && r.End >= (uint)index);
        if (Enumerable.Range(0, opacities.Count).Any(i => !Covered(i)))
            layers.Add(new(TextMask(i => !Covered(i)), 1));
        foreach (var range in ordered)
            layers.Add(new(TextMask(i => range.Start <= (uint)i && range.End >= (uint)i), range.Opacity));
        return new(bodyShape, layers);

        SlideShape TextMask(Func<int, bool> visible)
        {
            var copy = SlideShowAnimationBuildPlanner.MaskParagraphs(shape, visible);
            copy.Fill = null;
            copy.Outline = null;
            copy.Effects = null;
            return copy;
        }
    }

    /// <summary>
    /// Resolves visibility without changing layout. Native renderers can apply these values
    /// around each paragraph's complete paint operation, including its bullet.
    /// </summary>
    public static IReadOnlyList<double> PlanOpacities(
        SlideShape shape, IReadOnlyList<PresentationVideoParagraphRangeState> ranges)
    {
        ArgumentNullException.ThrowIfNull(shape);
        ArgumentNullException.ThrowIfNull(ranges);

        if (shape.Kind != SlideShapeKind.AutoShape || shape.IsHidden || !double.IsFinite(shape.RotationDeg) ||
            shape.FlipH || shape.FlipV || shape.Effects?.Scene3d is not null ||
            shape.TextBody is not { ColumnCount: 1, VerticalType: TextVerticalType.Horizontal, WarpPreset: null } body ||
            body.Paragraphs.Count == 0 || body.Paragraphs.Any(p => p.BulletKind == BulletKind.Image ||
                p.Runs.Any(r => r.Math is not null || r.InlineImage is not null || r.InlineOleObject is not null ||
                    r.InlineTable is not null || r.TextOutline is not null || r.TextShadow is not null ||
                    r.TextReflection is not null || r.TextGlow is not null || r.TextSoftEdge is not null)))
            throw new NotSupportedException("Paragraph video layers require a supported horizontal text shape.");

        var ordered = ranges.OrderBy(r => r.Start).ToArray();
        for (int i = 0; i < ordered.Length; i++)
        {
            var range = ordered[i];
            if (range.Start > range.End || range.End >= body.Paragraphs.Count ||
                !double.IsFinite(range.Opacity) || range.Opacity < 0 || range.Opacity > 1 ||
                (i > 0 && range.Start <= ordered[i - 1].End))
                throw new ArgumentException("Paragraph ranges must be valid, disjoint, and have finite unit opacity.", nameof(ranges));
        }

        var opacities = Enumerable.Repeat(1d, body.Paragraphs.Count).ToArray();
        foreach (var range in ordered)
            for (int i = (int)range.Start; i <= (int)range.End; i++)
                opacities[i] = range.Opacity;
        return opacities;
    }
}
