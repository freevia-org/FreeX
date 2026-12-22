using FreeW.Core.Model;

namespace FreeW.App.Presentation.DocumentView;

public static class DrawingObjectTextTypography
{
    public readonly record struct DisplayElement(string Text, RunFormatting Formatting, bool IsSmallCapital);

    public static DisplayElement Resolve(string element, RunFormatting formatting, double defaultFontSizePt)
    {
        if (formatting.AllCaps)
        {
            var upper = element.ToUpperInvariant();
            return new(upper.Length == element.Length ? upper : element, formatting, false);
        }
        if (formatting.SmallCaps)
        {
            var segments = SyntheticSmallCapsPlanner.Split(element);
            if (segments.Count > 0)
            {
                var upper = string.Concat(segments.Select(s => s.Text));
                if (upper.Length == element.Length)
                    return new(upper, formatting with
                    {
                        FontSizePt = (formatting.FontSizePt ?? defaultFontSizePt) * SyntheticSmallCapsPlanner.SmallCapScale
                    }, true);
            }
        }
        return new(element, formatting, false);
    }

    public static double Advance(string element, RunFormatting formatting) =>
        RunCharacterSpacingPlanner.IsSpacedElement(element)
            ? RunCharacterSpacingPlanner.ResolveAdvanceDip(formatting) : 0;
}
