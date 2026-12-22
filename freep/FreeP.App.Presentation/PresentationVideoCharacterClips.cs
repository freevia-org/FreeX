using Free.Shared.Drawing;
using FreeP.Core.Model;

namespace FreeP.App.Compositor;

public sealed record PresentationVideoCharacterClip(double Opacity, IReadOnlyList<LayoutRect> Rects);

public sealed class PresentationVideoCharacterMeasurementException(string message) : InvalidOperationException(message);

public sealed record PresentationVideoCharacterClips(
    IReadOnlyList<LayoutRect> Unanimated, IReadOnlyList<PresentationVideoCharacterClip> Ranges)
{
    // Measure against the same native text layout used by the host. A failed
    // measurement must not silently broaden a range to the entire shape.
    public static PresentationVideoCharacterClips Resolve(Slide slide, PresentationVideoShapeAnimationState state,
        SlideShowCharacterRangeMeasure measure, double width, double height)
    {
        var matches = slide.Shapes.Where(s => s.Id == state.ShapeId).ToArray();
        if (matches.Length != 1)
            throw new PresentationVideoCharacterMeasurementException($"Cannot resolve character target shape {state.ShapeId}.");
        var shape = matches[0];
        var clips = new List<PresentationVideoCharacterClip>();
        foreach (var range in state.CharacterRanges)
        {
            var rects = measure.Measure(shape, range.Start, range.End);
            if (rects is null || rects.Count == 0 || rects.Any(r =>
                !double.IsFinite(r.X) || !double.IsFinite(r.Y) || !double.IsFinite(r.Width) ||
                !double.IsFinite(r.Height) || r.Width <= 0 || r.Height <= 0))
                throw new PresentationVideoCharacterMeasurementException($"Cannot measure character target {range.Start}-{range.End} on shape {state.ShapeId}.");
            // Separate ranges must not paint the same pixels twice (for example,
            // when a native layout maps two characters to one ligature).
            if (clips.Any(clip => clip.Rects.Any(a => rects.Any(b =>
                Math.Min(a.X + a.Width, b.X + b.Width) - Math.Max(a.X, b.X) > 0.01 &&
                Math.Min(a.Y + a.Height, b.Y + b.Height) - Math.Max(a.Y, b.Y) > 0.01))))
                throw new PresentationVideoCharacterMeasurementException($"Character targets overlap in layout on shape {state.ShapeId}.");
            clips.Add(new(range.Opacity, rects));
        }
        return new(SlideShowCharacterRangeGeometry.Complement(clips.SelectMany(c => c.Rects).ToArray(), width, height), clips);
    }

    public static void Validate(Presentation presentation, int slideIndex,
        IReadOnlyList<PresentationVideoShapeAnimationState> states, Func<SlideShowCharacterRangeMeasure> createMeasure)
    {
        var characterStates = states.Where(s => s.CharacterRanges.Count > 0).ToArray();
        if (characterStates.Length == 0) return;
        using var measure = createMeasure();
        foreach (var state in characterStates)
            Resolve(presentation.Slides[slideIndex], state, measure,
                presentation.SlideSizeCxEmu / 9525d, presentation.SlideSizeCyEmu / 9525d);
    }
}
