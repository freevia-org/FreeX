namespace FreeW.App.Presentation.DocumentView;

public readonly record struct BorderStroke(double X1, double Y1, double X2, double Y2);

public static class BorderStrokePlanner
{
    public static IReadOnlyList<BorderStroke> WaveBorderStrokes(
        double left, double top, double right, double bottom,
        bool drawTop, bool drawLeft, bool drawBottom, bool drawRight)
    {
        if (right <= left || bottom <= top)
            return [];

        var strokes = new List<BorderStroke>();
        void Add(double length, Func<double, double, (double X, double Y)> project)
        {
            var offsets = TableCellBorderVisualPlanner.BuildWaveOffsets(length);
            for (var i = 1; i < offsets.Count; i++)
            {
                var a = project(offsets[i - 1].AlongDip, offsets[i - 1].OutwardDip);
                var b = project(offsets[i].AlongDip, offsets[i].OutwardDip);
                strokes.Add(new(a.X, a.Y, b.X, b.Y));
            }
        }

        if (drawTop) Add(right - left, (along, outward) => (left + along, top - outward));
        if (drawLeft) Add(bottom - top, (along, outward) => (left - outward, top + along));
        if (drawBottom) Add(right - left, (along, outward) => (left + along, bottom + outward));
        if (drawRight) Add(bottom - top, (along, outward) => (right + outward, top + along));
        return strokes;
    }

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
