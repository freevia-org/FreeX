namespace Free.Shared.Drawing;

/// <summary>Evaluates the OOXML circularArrow preset in shape coordinates.</summary>
public static class CircularArrowGeometry
{
    private const double Turn = 21600000;
    private const double RadiansPerUnit = 2 * Math.PI / Turn;
    private static readonly string[] AdjustmentNames = ["adj1", "adj2", "adj3", "adj4", "adj5"];
    private static readonly string[][] Formulas = CircularArrowGuides.Formulas.Split('\n',
        StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(line => line.Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToArray();
    private static readonly IReadOnlyDictionary<string, string[][]> HandleFormulas =
        new Dictionary<string, string[][]>
        {
            ["adj1"] = SelectFormulas("xF", "yF"),
            ["adj2"] = SelectFormulas("xA", "yA"),
            ["adj4"] = SelectFormulas("xE", "yE"),
            ["adj5"] = SelectFormulas("xB", "yB")
        };
    private static readonly IReadOnlyDictionary<string, double> Constants = Formulas
        .SelectMany(f => f.Skip(2)).Distinct()
        .Where(s => double.TryParse(s, System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out _))
        .ToDictionary(s => s, s => double.Parse(s, System.Globalization.CultureInfo.InvariantCulture));
    private sealed record Instruction(int Destination, string Operation, int X, int Y, int Z);
    private static readonly Dictionary<string, int> Slots = CreateSlots();
    private static readonly Instruction[] Program = Formulas.Select(Compile).ToArray();
    private static readonly IReadOnlyDictionary<string, Instruction[]> HandlePrograms =
        HandleFormulas.ToDictionary(pair => pair.Key, pair => pair.Value.Select(Compile).ToArray());
    private static readonly double[] InitialValues = CreateInitialValues();

    private static Dictionary<string, int> CreateSlots()
    {
        var names = new[] { "w", "h", "ss", "wd2", "hd2", "hc", "vc", "cd2", "cd4",
            "adj1", "adj2", "adj3", "adj4", "adj5" };
        var slots = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var name in names.Concat(Constants.Keys).Concat(Formulas.Select(f => f[0])))
            slots.TryAdd(name, slots.Count);
        return slots;
    }

    private static Instruction Compile(string[] f) => new(Slots[f[0]], f[1], Slots[f[2]],
        f.Length > 3 ? Slots[f[3]] : -1, f.Length > 4 ? Slots[f[4]] : -1);

    private static double[] CreateInitialValues()
    {
        var values = new double[Slots.Count];
        foreach (var pair in Constants) values[Slots[pair.Key]] = pair.Value;
        values[Slots["cd2"]] = Turn / 2;
        values[Slots["cd4"]] = Turn / 4;
        values[Slots["adj1"]] = 12500;
        values[Slots["adj2"]] = 1142319;
        values[Slots["adj3"]] = 20457681;
        values[Slots["adj4"]] = 10800000;
        values[Slots["adj5"]] = 12500;
        return values;
    }

    // Walk backwards so every dependency is included, preserving the preset's evaluation order.
    private static string[][] SelectFormulas(params string[] outputs)
    {
        var needed = new HashSet<string>(outputs, StringComparer.Ordinal);
        var selected = new List<string[]>();
        for (var i = Formulas.Length - 1; i >= 0; i--)
        {
            var formula = Formulas[i];
            if (!needed.Remove(formula[0]))
                continue;
            selected.Add(formula);
            foreach (var operand in formula.Skip(2))
                needed.Add(operand);
        }
        selected.Reverse();
        return selected.ToArray();
    }

    private static LayoutPoint HandlePosition(LayoutRect bounds, IReadOnlyDictionary<string, double> values, string name, double[] scratch)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0 || !HandleFormulas.ContainsKey(name))
            throw new InvalidOperationException("Sequence contains no matching element");
        var suffix = name switch
        {
            "adj1" => "F",
            "adj2" => "A",
            "adj4" => "E",
            "adj5" => "B",
            _ => throw new ArgumentOutOfRangeException(nameof(name))
        };
        var guides = EvaluateSlots(bounds, values, HandlePrograms[name], scratch);
        return new LayoutPoint(bounds.Left + guides[Slots["x" + suffix]], bounds.Top + guides[Slots["y" + suffix]]);
    }

    public sealed record Handle(string Name, LayoutPoint Position, double Value, double Minimum, double Maximum);

    /// <summary>Returns the preset's connection sites in DrawingML index order.</summary>
    public static IReadOnlyList<LayoutPoint> GetConnectionSites(LayoutRect bounds,
        IReadOnlyDictionary<string, double>? adjustments)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0)
            return [];

        var g = Evaluate(bounds, adjustments);
        LayoutPoint Point(string suffix) => new(bounds.Left + g["x" + suffix], bounds.Top + g["y" + suffix]);
        return [Point("I"), Point("Gp"), Point("A"), Point("Bp")];
    }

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
        var scratch = new double[InitialValues.Length];
        var angle = values.GetValueOrDefault("adj3", 20457681);
        var radius = handle.Value;
        double Error()
        {
            values["adj1"] = radius;
            values["adj3"] = angle;
            var p = HandlePosition(bounds, values, "adj1", scratch);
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
        var scratch = new double[InitialValues.Length];
        double Error(double value)
        {
            values[handle.Name] = value;
            var candidate = HandlePosition(bounds, values, handle.Name, scratch);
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
        var values = EvaluateSlots(bounds, adjustments, Program);
        return Slots.ToDictionary(pair => pair.Key, pair => values[pair.Value], StringComparer.Ordinal);
    }

    private static double[] EvaluateSlots(LayoutRect bounds, IReadOnlyDictionary<string, double>? adjustments,
        Instruction[] instructions, double[]? scratch = null)
    {
        var g = scratch ?? new double[InitialValues.Length];
        Array.Copy(InitialValues, g, InitialValues.Length);
        var w = bounds.Width;
        var h = bounds.Height;
        g[Slots["w"]] = w;
        g[Slots["h"]] = h;
        g[Slots["ss"]] = Math.Min(w, h);
        g[Slots["wd2"]] = g[Slots["hc"]] = w / 2;
        g[Slots["hd2"]] = g[Slots["vc"]] = h / 2;
        if (adjustments is not null)
            foreach (var name in AdjustmentNames)
                if (adjustments.TryGetValue(name, out var value) && double.IsFinite(value))
                    g[Slots[name]] = value;

        static double Divide(double a, double b) => b == 0 ? 0 : a / b;
        foreach (var f in instructions)
        {
            var x = g[f.X];
            var y = f.Y >= 0 ? g[f.Y] : 0;
            var z = f.Z >= 0 ? g[f.Z] : 0;
            var result = f.Operation switch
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
            g[f.Destination] = double.IsFinite(result) ? result : 0;
        }
        return g;
    }
}
