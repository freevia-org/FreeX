using System.Globalization;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Text;

/// <summary>Samples the DrawingML paths for Button text warps by distance along each path.</summary>
public sealed class WordArtButtonPaths
{
    private const int Samples = 512;
    private readonly List<Path> _paths = [];

    public WordArtButtonPaths(string preset, double width, double height,
        IReadOnlyList<DrawingShapeAdjustValue>? adjustments)
    {
        double Guide(string name, double fallback)
        {
            var parts = adjustments?.LastOrDefault(value => value.Name == name)?.Formula.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            return parts is ["val", var number] && double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value)
                ? value : fallback;
        }

        var pour = preset == "textButtonPour";
        var degrees = Math.Clamp(Guide(pour ? "adj1" : "adj", 10800000), 0, 21599999) / 60000;
        var start = degrees == 0 ? 0 : degrees < 90 ? 2 * (90 - degrees)
            : degrees < 180 ? 180 : degrees < 270 ? -2 * (270 - degrees) : 0;
        var opposite = start == 0 ? 0 : 360 - start;
        var turn = degrees == 0 ? 180 : degrees < 90 ? 2 * (90 - degrees)
            : degrees < 180 ? 180 : degrees < 270 ? -2 * (270 - degrees) : -180;
        var left = degrees > 0 && degrees < 180;
        var topStart = left ? opposite : start;
        var bottomStart = left ? start : opposite;
        var topSweep = left ? turn : -turn;
        var bottomSweep = -topSweep;
        var ratio = pour ? Math.Clamp(Guide("adj2", 50000) / 100000, 0.4, 0.99) : 1;

        Path Arc(double radiusScale, double angle, double sweep) => new(t =>
        {
            var radians = (angle + sweep * t) * Math.PI / 180;
            var rx = Math.Max(0.000001, width * radiusScale / 2);
            var ry = Math.Max(0.000001, height * radiusScale / 2);
            var radius = 1 / Math.Sqrt(Math.Pow(Math.Cos(radians) / rx, 2) + Math.Pow(Math.Sin(radians) / ry, 2));
            return (width / 2 + radius * Math.Cos(radians), height / 2 + radius * Math.Sin(radians));
        });
        Path Line(double x1, double x2, double y) => new(t => (x1 + (x2 - x1) * t, y));

        _paths.Add(Arc(1, topStart, topSweep));
        if (pour)
        {
            _paths.Add(Arc(ratio, topStart, topSweep));
            var dy = height * (1 - ratio) / 4;
            var halfWidth = width * ratio / 2 * Math.Sqrt(Math.Max(0, 1 - Math.Pow(dy / (height * ratio / 2), 2)));
            _paths.Add(Line(width / 2 - halfWidth, width / 2 + halfWidth, height / 2 - dy));
            _paths.Add(Line(width / 2 - halfWidth, width / 2 + halfWidth, height / 2 + dy));
            _paths.Add(Arc(ratio, bottomStart, bottomSweep));
        }
        else
            _paths.Add(Line(0, width, height / 2));
        _paths.Add(Arc(1, bottomStart, bottomSweep));
    }

    /// <summary>Maps a glyph baseline and its local horizontal and vertical vectors into the warp.</summary>
    public (double X, double Y, double Angle, double ScaleX, double ScaleY, double Shear) Map(
        double horizontalFraction, double baselineFraction, int lineIndex, int lineCount,
        double naturalWidth, double lineHeight)
    {
        lineCount = Math.Max(1, lineCount);
        var v = (Math.Clamp(lineIndex, 0, lineCount - 1) + Math.Clamp(baselineFraction, 0, 1)) / lineCount;
        (double X, double Y) At(double t, double vertical)
        {
            var position = Math.Clamp(vertical, 0, 1) * (_paths.Count - 1);
            var index = Math.Min((int)position, _paths.Count - 2);
            var f = position - index;
            var a = _paths[index].At(t);
            var b = _paths[index + 1].At(t);
            return (a.X + (b.X - a.X) * f, a.Y + (b.Y - a.Y) * f);
        }

        var t = Math.Clamp(horizontalFraction, 0, 1);
        var point = At(t, v);
        const double step = 0.0001;
        var t0 = Math.Max(0, t - step);
        var t1 = Math.Min(1, t + step);
        var a = At(t0, v);
        var b = At(t1, v);
        var ux = (b.X - a.X) / ((t1 - t0) * Math.Max(0.000001, naturalWidth));
        var uy = (b.Y - a.Y) / ((t1 - t0) * Math.Max(0.000001, naturalWidth));
        var v0 = Math.Max(0, v - step);
        var v1 = Math.Min(1, v + step);
        a = At(t, v0);
        b = At(t, v1);
        var divisor = (v1 - v0) * Math.Max(0.000001, lineHeight) * lineCount;
        var vx = (b.X - a.X) / divisor;
        var vy = (b.Y - a.Y) / divisor;
        var sx = Math.Sqrt(ux * ux + uy * uy);
        if (sx < 0.000001) return (point.X, point.Y, 0, 0, 0, 0);
        var tx = ux / sx;
        var ty = uy / sx;
        var sy = tx * vy - ty * vx;
        var shear = Math.Abs(sy) < 0.000001 ? 0 : (tx * vx + ty * vy) / sy;
        return (point.X, point.Y, Math.Atan2(uy, ux), sx, sy, shear);
    }

    private sealed class Path
    {
        private readonly (double X, double Y)[] _points = new (double, double)[Samples + 1];
        private readonly double[] _lengths = new double[Samples + 1];

        public Path(Func<double, (double X, double Y)> sample)
        {
            for (var i = 0; i <= Samples; i++)
            {
                _points[i] = sample((double)i / Samples);
                if (i == 0) continue;
                var dx = _points[i].X - _points[i - 1].X;
                var dy = _points[i].Y - _points[i - 1].Y;
                _lengths[i] = _lengths[i - 1] + Math.Sqrt(dx * dx + dy * dy);
            }
        }

        public (double X, double Y) At(double fraction)
        {
            var distance = Math.Clamp(fraction, 0, 1) * _lengths[Samples];
            var index = Array.BinarySearch(_lengths, distance);
            if (index < 0) index = ~index - 1;
            index = Math.Clamp(index, 0, Samples - 1);
            var length = _lengths[index + 1] - _lengths[index];
            var f = length > 0 ? (distance - _lengths[index]) / length : 0;
            return (_points[index].X + (_points[index + 1].X - _points[index].X) * f,
                _points[index].Y + (_points[index + 1].Y - _points[index].Y) * f);
        }
    }
}
