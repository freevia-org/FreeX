using FreeW.Core.Model;

namespace FreeW.App.Presentation.DocumentView;

/// <summary>Local text-frame geometry, before text-direction and shape/group transforms.</summary>
internal readonly record struct ShapeTextFrame(
    double Left, double Top, double Width, double Height,
    ShapeTextAnchor Anchor, bool CenterTextBounds, bool IsLegacy);

internal static class ShapeTextFramePlanner
{
    private const double EmuPerDip = 9525;

    internal static ShapeTextFrame Resolve(ShapeTextBodyProperties? properties, double width, double height)
    {
        // Property-only compatibility boundary: the model currently collapses newly authored null,
        // imported empty bodyPr and absent bodyPr. Retain the old generic-plan geometry for null;
        // this is NOT a Word/schema default. Resolving provenance/theme defaults is separate work.
        if (properties is null)
        {
            const double inset = DrawingObjectTextLayoutPlanner.TextInsetDip;
            return new(inset, inset, Math.Max(1, width - inset * 2), Math.Max(1, height - inset * 2),
                ShapeTextAnchor.Top, false, true);
        }

        // CT_TextBodyProperties fallback values (also the type of wps:bodyPr). These are used for
        // unspecified fields of an authored record only; applicable theme inheritance is not yet
        // modeled here. Explicit zero/false must win, and signed coordinate32 insets stay signed.
        var left = (properties.LeftInsetEmu ?? 91440) / EmuPerDip;
        var right = (properties.RightInsetEmu ?? 91440) / EmuPerDip;
        var top = (properties.TopInsetEmu ?? 45720) / EmuPerDip;
        var bottom = (properties.BottomInsetEmu ?? 45720) / EmuPerDip;
        var anchor = properties.Anchor ?? ShapeTextAnchor.Top;
        anchor = anchor switch
        {
            ShapeTextAnchor.Top or ShapeTextAnchor.Center or ShapeTextAnchor.Bottom => anchor,
            // Office does not allow just/dist. Preserve their interchange values and the existing
            // top-placement fallback, without claiming their visual behavior is Word-compatible.
            ShapeTextAnchor.Justified or ShapeTextAnchor.Distributed => ShapeTextAnchor.Top,
            _ => throw new ArgumentOutOfRangeException(nameof(properties), "Unknown textbox anchor."),
        };
        return new(left, top, Math.Max(1, width - left - right), Math.Max(1, height - top - bottom),
            anchor, properties.AnchorCenter ?? false, false);
    }

    internal static double VerticalOffset(ShapeTextFrame frame, double naturalHeight) => frame.Anchor switch
    {
        ShapeTextAnchor.Center => (frame.Height - naturalHeight) / 2,
        ShapeTextAnchor.Bottom => frame.Height - naturalHeight,
        _ => 0,
    };
}
