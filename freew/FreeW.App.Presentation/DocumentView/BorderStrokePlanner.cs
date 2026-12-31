namespace FreeW.App.Presentation.DocumentView;

public readonly record struct BorderStroke(double X1, double Y1, double X2, double Y2);

public static class BorderStrokePlanner
{
    public static IReadOnlyList<BorderStroke> DoubleBorderStrokes(
        double left, double top, double right, double bottom, double width,
        bool drawTop, bool drawLeft, bool drawBottom, bool drawRight)
    {
        if (right <= left || bottom <= top || width <= 0)
            return [];

        var strokes = new List<BorderStroke>(8);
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
}
