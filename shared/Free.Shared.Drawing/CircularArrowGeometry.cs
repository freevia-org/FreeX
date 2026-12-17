namespace Free.Shared.Drawing;

/// <summary>Evaluates the OOXML circularArrow preset in shape coordinates.</summary>
public static class CircularArrowGeometry
{
    private const double Turn = 21600000;
    private const double RadiansPerUnit = 2 * Math.PI / Turn;
    private static readonly string[][] Formulas = CircularArrowGuides.Formulas.Split('\n',
        StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(line => line.Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToArray();

    public sealed record Handle(string Name, LayoutPoint Position, double Value, double Minimum, double Maximum);

    public static IReadOnlyList<Handle> GetHandles(LayoutRect bounds, IReadOnlyDictionary<string, double>? adjustments)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0)
            return [];
        var g = Evaluate(bounds, adjustments);
        LayoutPoint Point(string suffix) => new(bounds.Left + g["x" + suffix], bounds.Top + g["y" + suffix]);
        return
        [
            new("adj2", Point("A"), g["aAng"], 0, g["maxAng"]),
            new("adj4", Point("E"), g["stAng"], 0, Turn - 1),
            new("adj1", Point("F"), g["a1"], 0, g["maxAdj1"]),
            new("adj5", Point("B"), g["a5"], 0, 25000)
        ];
    }

    // The third polar handle controls both adj1 (radius) and adj3 (angle).
    public static (double Radius, double Angle) FindHeadHandleValues(LayoutRect bounds,
        IReadOnlyDictionary<string, double> adjustments, Handle handle, LayoutPoint pointer)
    {
        var values = new Dictionary<string, double>(adjustments);
        var angle = values.GetValueOrDefault("adj3", 20457681);
        var radius = handle.Value;
        double Error()
        {
            values["adj1"] = radius;
            values["adj3"] = angle;
            var p = GetHandles(bounds, values).First(h => h.Name == "adj1").Position;
            return (p.X - pointer.X) * (p.X - pointer.X) + (p.Y - pointer.Y) * (p.Y - pointer.Y);
        }

        static double Search(double current, double min, double max, Func<double, double> error)
        {
            const int count = 48;
            var step = (max - min) / count;
            var best = Math.Clamp(current, min, max);
            var bestError = error(best);
            for (var i = 0; i <= count; i++)
            {
                var v = min + i * step;
                var e = error(v);
                if (e < bestError) (best, bestError) = (v, e);
            }
            var lo = Math.Max(min, best - step);
            var hi = Math.Min(max, best + step);
            for (var i = 0; i < 32; i++)
            {
                var a = lo + (hi - lo) / 3;
                var b = hi - (hi - lo) / 3;
                if (error(a) < error(b)) hi = b; else lo = a;
            }
            var refined = (lo + hi) / 2;
            return error(refined) < bestError ? refined : best;
        }

        for (var i = 0; i < 3; i++)
        {
            radius = Search(radius, handle.Minimum, handle.Maximum, v => { radius = v; return Error(); });
            angle = Search(angle, 1, Turn - 1, v => { angle = v; return Error(); });
        }
        return (radius, angle);
    }

    public static double FindHandleValue(LayoutRect bounds, IReadOnlyDictionary<string, double> adjustments,
        Handle handle, LayoutPoint pointer)
    {
        var values = new Dictionary<string, double>(adjustments);
        double Error(double value)
        {
            values[handle.Name] = value;
            var candidate = GetHandles(bounds, values).First(h => h.Name == handle.Name).Position;
            var dx = candidate.X - pointer.X;
            var dy = candidate.Y - pointer.Y;
            return dx * dx + dy * dy;
        }

        // The polar intersection can change branches. Bracket the best of a coarse
        // sweep before refining, instead of assuming a globally monotone mapping.
        const int steps = 48;
        var step = (handle.Maximum - handle.Minimum) / steps;
        if (step <= 0)
            return handle.Minimum;
        var best = Math.Clamp(handle.Value, handle.Minimum, handle.Maximum);
        var bestError = Error(best);
        for (var i = 0; i <= steps; i++)
        {
            var value = handle.Minimum + i * step;
            var error = Error(value);
            if (error < bestError)
                (best, bestError) = (value, error);
        }
        var lo = Math.Max(handle.Minimum, best - step);
        var hi = Math.Min(handle.Maximum, best + step);
        for (var i = 0; i < 32; i++)
        {
            var a = lo + (hi - lo) / 3;
            var b = hi - (hi - lo) / 3;
            if (Error(a) < Error(b))
                hi = b;
            else
                lo = a;
        }
        var refined = (lo + hi) / 2;
        return Error(refined) < bestError ? refined : best;
    }

    internal static ShapeGeometry Build(LayoutRect bounds, IReadOnlyDictionary<string, double>? adjustments)
    {
        var g = Evaluate(bounds, adjustments);
        LayoutPoint Point(string suffix) => new(bounds.Left + g["x" + suffix], bounds.Top + g["y" + suffix]);
        var center = new LayoutPoint(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2);
        var segments = new List<ShapeSegment>();
        var start = Point("E");
        AddArc(segments, center, g["rw1"], g["rh1"], g["stAng"], g["swAng"]);
        segments.Add(ShapeSegment.LineTo(Point("Gp")));
        segments.Add(ShapeSegment.LineTo(Point("A")));
        segments.Add(ShapeSegment.LineTo(Point("Bp")));
        segments.Add(ShapeSegment.LineTo(Point("C")));
        AddArc(segments, center, g["rw2"], g["rh2"], g["istAng"], g["iswAng"]);
        return new ShapeGeometry([new ShapeContour(start, segments, Closed: true, Filled: true)]);
    }

    private static void AddArc(List<ShapeSegment> segments, LayoutPoint center, double rx, double ry,
        double start, double sweep)
    {
        if (rx < 0 || ry < 0 || (rx == 0 && ry == 0) || sweep == 0)
            return;

        // DrawingML angles are polar angles, not ellipse parameters. Cubic pieces
        // of at most 90 degrees keep the two desktop adapters on the same path.
        double Parameter(double angle)
        {
            // At a collapsed radius, use the limiting ellipse parameter. In particular,
            // axis crossings still reach the ends of the remaining radius.
            var turns = Math.Floor(angle / Turn);
            var normalized = angle - turns * Turn;
            if (normalized % (Turn / 4) == 0)
                return (turns + normalized / Turn) * 2 * Math.PI;
            var radians = normalized * RadiansPerUnit;
            var sin = Math.Sin(radians);
            var cos = Math.Cos(radians);
            var parameter = Math.Atan2(rx * sin, ry * cos);
            // A collapsed radius can produce negative zero. Unwrap by the
            // polar quadrant so the limiting sweep still crosses the axis.
            if (normalized > Turn / 2 && parameter <= 0) parameter += 2 * Math.PI;
            return turns * 2 * Math.PI + parameter;
        }
        var a = Parameter(start);
        var end = Parameter(start + sweep);
        var delta = end - a;
        if (Math.Abs(sweep) >= Turn)
            delta = Math.CopySign(2 * Math.PI, sweep);
        var count = Math.Max(1, (int)Math.Ceiling(Math.Abs(delta) / (Math.PI / 2)));
        var step = delta / count;
        LayoutPoint At(double t) => new(center.X + rx * Math.Cos(t), center.Y + ry * Math.Sin(t));
        LayoutPoint Control(double t, double k) => new(center.X + rx * (Math.Cos(t) - k * Math.Sin(t)),
            center.Y + ry * (Math.Sin(t) + k * Math.Cos(t)));
        for (var i = 0; i < count; i++)
        {
            var b = a + step;
            var k = 4.0 / 3 * Math.Tan(step / 4);
            segments.Add(ShapeSegment.BezierTo(Control(a, k), Control(b, -k), At(b)));
            a = b;
        }
    }

    private static Dictionary<string, double> Evaluate(LayoutRect bounds, IReadOnlyDictionary<string, double>? adjustments)
    {
        var w = bounds.Width;
        var h = bounds.Height;
        var g = new Dictionary<string, double>(StringComparer.Ordinal)
        {
            ["w"] = w, ["h"] = h, ["ss"] = Math.Min(w, h), ["wd2"] = w / 2,
            ["hd2"] = h / 2, ["hc"] = w / 2, ["vc"] = h / 2, ["cd2"] = Turn / 2, ["cd4"] = Turn / 4,
            ["adj1"] = 12500, ["adj2"] = 1142319, ["adj3"] = 20457681,
            ["adj4"] = 10800000, ["adj5"] = 12500
        };
        if (adjustments is not null)
            foreach (var name in new[] { "adj1", "adj2", "adj3", "adj4", "adj5" })
                if (adjustments.TryGetValue(name, out var value) && double.IsFinite(value))
                    g[name] = value;

        double Value(string token) => g.TryGetValue(token, out var value) ? value :
            double.Parse(token, System.Globalization.CultureInfo.InvariantCulture);
        static double Divide(double a, double b) => b == 0 ? 0 : a / b;
        foreach (var f in Formulas)
        {
            var x = Value(f[2]);
            var y = f.Length > 3 ? Value(f[3]) : 0;
            var z = f.Length > 4 ? Value(f[4]) : 0;
            var result = f[1] switch
            {
                "pin" => Math.Max(x, Math.Min(y, z)),
                "*/" => Divide(x * y, z),
                "+-" => x + y - z,
                "+/" => Divide(x + y, z),
                "?:" => x > 0 ? y : z,
                "at2" => Math.Atan2(y, x) / RadiansPerUnit,
                "sin" => x * Math.Sin(y * RadiansPerUnit),
                "cos" => x * Math.Cos(y * RadiansPerUnit),
                "cat2" => x * Math.Cos(Math.Atan2(z, y)),
                "sat2" => x * Math.Sin(Math.Atan2(z, y)),
                "mod" => Math.Sqrt(x * x + y * y + z * z),
                "sqrt" => Math.Sqrt(Math.Max(0, x)),
                "min" => Math.Min(x, y),
                "max" => Math.Max(x, y),
                "abs" => Math.Abs(x),
                _ => throw new InvalidOperationException("Unknown circularArrow guide operator.")
            };
            g[f[0]] = double.IsFinite(result) ? result : 0;
        }
        return g;
    }
}
