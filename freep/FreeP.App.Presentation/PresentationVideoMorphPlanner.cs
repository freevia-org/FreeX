using FreeP.Core.Model;
using Free.Shared.Drawing;

namespace FreeP.App.Compositor;

/// <summary>
/// A conservative object-space Morph for video. The target scene is rendered at
/// interpolated geometry, not as a transformed slide bitmap. The caller must
/// verify that the rendered initial scene equals the outgoing scene before use.
/// </summary>
public sealed class PresentationVideoMorphPlan
{
    internal sealed record ObjectTransform(uint Id, double X, double Y, double ScaleX, double ScaleY, double Rotation,
        bool FadeIn = false);
    internal readonly IReadOnlyList<ObjectTransform> _objects;
    public bool UsesSourceScene { get; }
    private readonly PresentationVideoMorphPlan? _outgoing;
    public bool IsMixed => _outgoing is not null;

    internal PresentationVideoMorphPlan(PresentationVideoMorphPlan outgoing, PresentationVideoMorphPlan incoming)
    {
        _outgoing = outgoing;
        _objects = incoming._objects;
    }

    public bool UsesSourceSceneAt(double progress) => IsMixed ? !double.IsFinite(progress) || progress < 0.5 : UsesSourceScene;

    public IReadOnlyList<PresentationVideoShapeAnimationState> SampleOutgoingHandoff() =>
        _outgoing is not null ? SampleMixedScene(_outgoing, 0.5, 0) : throw new InvalidOperationException("Not a mixed Morph.");

    private static IReadOnlyList<PresentationVideoShapeAnimationState> SampleMixedScene(
        PresentationVideoMorphPlan scene, double progress, double opacity)
    {
        double remaining = 1 - progress;
        return scene._objects.Select(o => new PresentationVideoShapeAnimationState(o.Id, o.FadeIn ? opacity : 1,
            o.X * remaining, o.Y * remaining, Math.Pow(o.ScaleX, remaining), Math.Pow(o.ScaleY, remaining))
            { RotationDegrees = o.Rotation * remaining }).ToArray();
    }

    internal PresentationVideoMorphPlan(IReadOnlyList<ObjectTransform> objects, bool usesSourceScene = false)
    {
        _objects = objects;
        UsesSourceScene = usesSourceScene;
    }

    public IReadOnlyList<PresentationVideoShapeAnimationState> Sample(double progress)
    {
        progress = double.IsFinite(progress) ? Math.Clamp(progress, 0, 1) : 0;
        if (_outgoing is not null)
        {
            if (progress < 0.5) return SampleMixedScene(_outgoing, 1 - progress, 1 - 2 * progress);
            return SampleMixedScene(this, progress, 2 * progress - 1);
        }
        if (UsesSourceScene)
            progress = 1 - (double.IsFinite(progress) ? Math.Clamp(progress, 0, 1) : 0);
        double remaining = 1 - (double.IsFinite(progress) ? Math.Clamp(progress, 0, 1) : 0);
        return _objects.Select(o => new PresentationVideoShapeAnimationState(o.Id, o.FadeIn ? 1 - remaining : 1,
            o.X * remaining, o.Y * remaining, 1 + (o.ScaleX - 1) * remaining,
            1 + (o.ScaleY - 1) * remaining) { RotationDegrees = o.Rotation * remaining }).ToArray();
    }
}

public static class PresentationVideoMorphPlanner
{
    public static PresentationVideoMorphPlan? Plan(SlideTransition transition, Slide source, Slide target) =>
        Build(transition, source, target, false);

    private static PresentationVideoMorphPlan? Build(SlideTransition transition, Slide source, Slide target, bool allowDepartures)
    {
        ArgumentNullException.ThrowIfNull(transition);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        if (transition.Kind != TransitionKind.Morph || source.Animations.Count != 0 || target.Animations.Count != 0)
            return null;

        var matches = SlideShowMorphPlanner.Plan(transition, source, target);
        if (!allowDepartures && matches.Option == "byObject" && matches.UnmatchedSourceCount != 0)
        {
            var reversedMatches = SlideShowMorphPlanner.Plan(transition, target, source);
            if (reversedMatches.Matches.Count != matches.Matches.Count ||
                matches.Matches.Any(m => !reversedMatches.Matches.Any(r => r.Source == m.Target && r.Target == m.Source)))
                return null;
            var reverse = Build(transition, target, source, true);
            if (reverse is null) return null;
            if (matches.Matches.Count == target.Shapes.Count)
                return new PresentationVideoMorphPlan(reverse._objects, true);
            // Opposite shortest-arc choices at exactly 180 degrees would disagree at the handoff.
            if (matches.Matches.Any(m => Math.Abs(Math.IEEERemainder(m.Source.RotationDeg - m.Target.RotationDeg, 360)) == 180))
                return null;
            var forward = Build(transition, source, target, true);
            return forward is null ? null : new PresentationVideoMorphPlan(reverse, forward);
        }
        if (matches.Option != "byObject" ||
            (!allowDepartures && matches.UnmatchedSourceCount != 0) ||
            source.Shapes.Any(s => s.Id == 0) || source.Shapes.Select(s => s.Id).Distinct().Count() != source.Shapes.Count ||
            target.Shapes.Any(s => s.Id == 0) || target.Shapes.Select(s => s.Id).Distinct().Count() != target.Shapes.Count)
            return null;

        var objects = new List<PresentationVideoMorphPlan.ObjectTransform>();
        foreach (var match in matches.Matches)
        {
            var a = match.Source;
            var b = match.Target;
            // Text reflow, flips and groups cannot be represented by an affine
            // transform of the target's painted object.
            if (a.Kind != b.Kind || a.Kind is not (SlideShapeKind.AutoShape or SlideShapeKind.Picture) ||
                a.IsHidden || b.IsHidden || !double.IsFinite(a.RotationDeg) || !double.IsFinite(b.RotationDeg) ||
                Math.Abs(a.RotationDeg) > 360000 || Math.Abs(b.RotationDeg) > 360000 ||
                a.FlipH || a.FlipV || b.FlipH || b.FlipV ||
                a.ExtentCxEmu <= 0 || a.ExtentCyEmu <= 0 || b.ExtentCxEmu <= 0 || b.ExtentCyEmu <= 0)
                return null;

            double sx = (double)a.ExtentCxEmu / b.ExtentCxEmu;
            double sy = (double)a.ExtentCyEmu / b.ExtentCyEmu;
            if (sx is < 0.01 or > 100 || sy is < 0.01 or > 100 ||
                ((sx != 1 || sy != 1) && (!string.IsNullOrWhiteSpace(a.PlainText) || !string.IsNullOrWhiteSpace(b.PlainText))))
                return null;

            // The shared renderer scales in slide axes before rotating. Local
            // anisotropic scaling is representable only for axis-aligned targets.
            double targetAngle = Math.IEEERemainder(b.RotationDeg, 360);
            if (Math.Abs(sx - sy) > 1e-10)
            {
                double quarterTurns = targetAngle / 90;
                if (Math.Abs(quarterTurns - Math.Round(quarterTurns)) > 1e-10) return null;
                if (Math.Abs((long)Math.Round(quarterTurns)) % 2 == 1) (sx, sy) = (sy, sx);
            }
            // Use the shortest arc, with a deterministic positive half turn.
            double rotation = Math.IEEERemainder(a.RotationDeg - b.RotationDeg, 360);
            if (rotation == -180) rotation = 180;
            double x = ((double)a.OffsetXEmu - b.OffsetXEmu + (a.ExtentCxEmu - (double)b.ExtentCxEmu) / 2) / 9525;
            double y = ((double)a.OffsetYEmu - b.OffsetYEmu + (a.ExtentCyEmu - (double)b.ExtentCyEmu) / 2) / 9525;
            objects.Add(new(b.Id, x, y, sx, sy, rotation));
        }
        // Target-only objects enter at their authored painter position.
        var matchedTargets = matches.Matches.Select(m => m.Target).ToHashSet();
        foreach (var shape in target.Shapes.Where(s => !matchedTargets.Contains(s)))
        {
            if (shape.Kind is not (SlideShapeKind.AutoShape or SlideShapeKind.Picture) || shape.IsHidden ||
                shape.ExtentCxEmu <= 0 || shape.ExtentCyEmu <= 0)
                return null;
            objects.Add(new(shape.Id, 0, 0, 1, 1, 0, FadeIn: true));
        }
        return objects.Any(o => o.FadeIn || o.X != 0 || o.Y != 0 || o.ScaleX != 1 || o.ScaleY != 1 || o.Rotation != 0)
            ? new(objects) : null;
    }
}
