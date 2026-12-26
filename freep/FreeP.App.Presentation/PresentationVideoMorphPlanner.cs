using FreeP.Core.Model;
using Free.Shared.Drawing;

namespace FreeP.App.Compositor;

/// <summary>
/// A conservative object-space Morph for video. The target scene is rendered at
/// interpolated positions, not as a transformed slide bitmap. The caller must
/// verify that the rendered initial scene equals the outgoing scene before use.
/// </summary>
public sealed class PresentationVideoMorphPlan
{
    private readonly IReadOnlyList<(uint Id, double X, double Y)> _offsets;

    internal PresentationVideoMorphPlan(IReadOnlyList<(uint Id, double X, double Y)> offsets) => _offsets = offsets;

    public IReadOnlyList<PresentationVideoShapeAnimationState> Sample(double progress)
    {
        double remaining = 1 - (double.IsFinite(progress) ? Math.Clamp(progress, 0, 1) : 0);
        return _offsets.Select(o => new PresentationVideoShapeAnimationState(o.Id, 1,
            o.X * remaining, o.Y * remaining, 1, 1)).ToArray();
    }
}

public static class PresentationVideoMorphPlanner
{
    public static PresentationVideoMorphPlan? Plan(SlideTransition transition, Slide source, Slide target)
    {
        ArgumentNullException.ThrowIfNull(transition);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        if (transition.Kind != TransitionKind.Morph || source.Animations.Count != 0 || target.Animations.Count != 0)
            return null;

        var matches = SlideShowMorphPlanner.Plan(transition, source, target);
        if (matches.Option != "byObject" || matches.Matches.Count == 0 ||
            matches.UnmatchedSourceCount != 0 || matches.UnmatchedTargetCount != 0 ||
            source.Shapes.Any(s => s.Id == 0) || source.Shapes.Select(s => s.Id).Distinct().Count() != source.Shapes.Count ||
            target.Shapes.Any(s => s.Id == 0) || target.Shapes.Select(s => s.Id).Distinct().Count() != target.Shapes.Count)
            return null;

        var offsets = new List<(uint, double, double)>();
        foreach (var match in matches.Matches)
        {
            var a = match.Source;
            var b = match.Target;
            // Scaling text, rotation, groups and changing geometry require a richer scene model.
            if (a.Kind != b.Kind || a.Kind is not (SlideShapeKind.AutoShape or SlideShapeKind.Picture) ||
                a.IsHidden || b.IsHidden || a.RotationDeg != 0 || b.RotationDeg != 0 ||
                a.FlipH || a.FlipV || b.FlipH || b.FlipV ||
                a.ExtentCxEmu <= 0 || a.ExtentCyEmu <= 0 ||
                a.ExtentCxEmu != b.ExtentCxEmu || a.ExtentCyEmu != b.ExtentCyEmu)
                return null;
            offsets.Add((b.Id, ((double)a.OffsetXEmu - b.OffsetXEmu) / 9525,
                ((double)a.OffsetYEmu - b.OffsetYEmu) / 9525));
        }
        return offsets.Any(o => o.Item2 != 0 || o.Item3 != 0) ? new(offsets) : null;
    }
}
