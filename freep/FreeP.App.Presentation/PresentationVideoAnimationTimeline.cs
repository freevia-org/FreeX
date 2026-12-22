using Free.Shared.Drawing;
using FreeP.Core.Model;

namespace FreeP.App.Compositor;

public interface IPresentationVideoShapeAnimationRenderer
{
    byte[] RenderSlide(Presentation presentation, int slideIndex, int width, int height,
        IReadOnlyList<PresentationVideoShapeAnimationState> states);
}

public sealed record PresentationVideoAnimationSample(
    TimeSpan Offset, TimeSpan Duration, IReadOnlyList<PresentationVideoShapeAnimationState> States);

/// <summary>Animation samples occupy the remaining slide time after its transition.</summary>
public static class PresentationVideoAnimationTimeline
{
    public static IReadOnlyList<PresentationVideoAnimationSample> Samples(
        PresentationVideoShapeAnimationPlan plan, TimeSpan window)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (!plan.CanRender || window <= TimeSpan.Zero)
            throw new ArgumentException("A renderable plan and positive window are required.");
        var offsets = plan.SampleOffsetsMs;
        var samples = new List<PresentationVideoAnimationSample>(offsets.Count);
        for (int i = 0; i < offsets.Count; i++)
        {
            long start = Math.Min(window.Ticks, offsets[i] * TimeSpan.TicksPerMillisecond);
            long end = i + 1 < offsets.Count
                ? Math.Min(window.Ticks, offsets[i + 1] * TimeSpan.TicksPerMillisecond) : window.Ticks;
            if (end > start)
                samples.Add(new(TimeSpan.FromTicks(start), TimeSpan.FromTicks(end - start), plan.SampleAt(offsets[i])));
        }
        return samples;
    }

    /// <summary>Resolve the transform at the original operation's painter position.</summary>
    public static bool TryGetTransform(DrawOp op,
        IReadOnlyDictionary<uint, PresentationVideoShapeAnimationState>? states,
        out PresentationVideoShapeAnimationState? state, out ShapeAffineTransform transform)
    {
        state = null;
        transform = ShapeAffineTransform.Identity;
        if (states is null || op is not (DrawOp.Shape or DrawOp.Picture or DrawOp.Table or DrawOp.Chart)
            || op.SlideOwnedShapeId is not uint id || id == 0
            || !states.TryGetValue(id, out state))
            return false;
        LayoutRect bounds = op switch
        {
            DrawOp.Shape shape => shape.BoundsDip,
            DrawOp.Picture picture => picture.DestDip,
            DrawOp.Table table => table.BoundsDip,
            DrawOp.Chart chart => chart.BoundsDip,
            _ => default
        };
        double cx = bounds.X + bounds.Width / 2, cy = bounds.Y + bounds.Height / 2;
        double radians = state.RotationDegrees * Math.PI / 180;
        double cos = Math.Cos(radians), sin = Math.Sin(radians);
        double m11 = state.ScaleX * cos, m12 = state.ScaleX * sin;
        double m21 = -state.ScaleY * sin, m22 = state.ScaleY * cos;
        transform = new(m11, m12, m21, m22,
            cx - cx * m11 - cy * m21 + state.TranslateXDip,
            cy - cx * m12 - cy * m22 + state.TranslateYDip);
        return true;
    }
}
