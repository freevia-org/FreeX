using FreeW.Core.Model;

namespace FreeW.App.Presentation.DocumentView;

public sealed record RunDecorationVisualPlan(
    string? BackgroundColorHex,
    bool BackgroundIsCharacterShading,
    ShadingPattern CharacterShadingPattern,
    ParagraphBorder? Border,
    bool DrawTopBorder,
    bool DrawLeftBorder,
    bool DrawBottomBorder,
    bool DrawRightBorder,
    double BorderWidthDip)
{
    public bool HasBackground => !string.IsNullOrWhiteSpace(BackgroundColorHex);
    public bool HasBorder => Border is not null
        && (DrawTopBorder || DrawLeftBorder || DrawBottomBorder || DrawRightBorder);
}

public readonly record struct RunBorderStroke(double X1, double Y1, double X2, double Y2);

public static class RunDecorationVisualPlanner
{
    public const double MinimumBorderWidthDip = 1.0;

    public static IReadOnlyList<RunBorderStroke> DoubleBorderStrokes(
        double left, double top, double right, double bottom, double width,
        bool drawTop, bool drawLeft, bool drawBottom, bool drawRight)
    {
        if (right <= left || bottom <= top || width <= 0)
            return [];

        var strokes = new List<RunBorderStroke>(8);
        void Add(double l, double t, double r, double b)
        {
            if (drawTop) strokes.Add(new(l, t, r, t));
            if (drawLeft) strokes.Add(new(l, t, l, b));
            if (drawBottom) strokes.Add(new(l, b, r, b));
            if (drawRight) strokes.Add(new(r, t, r, b));
        }

        Add(left, top, right, bottom);
        var dx = Math.Min(width * 1.5, (right - left) / 3);
        var dy = Math.Min(width * 1.5, (bottom - top) / 3);
        Add(left + (drawLeft ? dx : 0), top + (drawTop ? dy : 0),
            right - (drawRight ? dx : 0), bottom - (drawBottom ? dy : 0));
        return strokes;
    }

    public static RunDecorationVisualPlan Build(RunFormatting formatting, double dipPerPoint = 1.0)
    {
        var hasCharacterShading = !string.IsNullOrWhiteSpace(formatting.CharacterShadingHex);
        var backgroundHex = hasCharacterShading
            ? formatting.CharacterShadingHex
            : formatting.HighlightColorHex;

        var border = formatting.CharacterBorder;
        var drawTop = false;
        var drawLeft = false;
        var drawBottom = false;
        var drawRight = false;
        var borderWidthDip = 0.0;

        if (border is not null)
        {
            drawTop = !border.BottomOnly && border.Top;
            drawLeft = !border.BottomOnly && border.Left;
            drawBottom = border.BottomOnly || border.Bottom;
            drawRight = !border.BottomOnly && border.Right;
            if (drawTop || drawLeft || drawBottom || drawRight)
                borderWidthDip = Math.Max(MinimumBorderWidthDip, border.WidthPt * Math.Max(0.01, dipPerPoint));
        }

        return new RunDecorationVisualPlan(
            backgroundHex,
            hasCharacterShading,
            hasCharacterShading ? formatting.CharacterShadingPattern : ShadingPattern.Clear,
            border,
            drawTop,
            drawLeft,
            drawBottom,
            drawRight,
            borderWidthDip);
    }
}
