using System.Globalization;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Text;

/// <summary>Samples an elliptical WordArt path by distance along the curve.</summary>
public sealed class WordArtCircularPath
{
    private const int Samples = 512;
    private readonly (double X, double Y)[] _points = new (double, double)[Samples + 1];
    private readonly double[] _distances = new double[Samples + 1];
    private readonly bool _pour;
    private readonly bool _ring;
    private readonly double _ringHeight;
    private readonly double _ratio;
    private readonly double _width;
    private readonly double _height;
    private readonly double _glyphHeight;
    private readonly int _lineCount;

    public WordArtCircularPath(string preset, double width, double height, double glyphHeight,
        IReadOnlyList<DrawingShapeAdjustValue>? adjustments, int lineCount = 1)
    {
        _width = width;
        _height = height;
        _lineCount = Math.Max(1, lineCount);
        _glyphHeight = Math.Clamp(glyphHeight, 0.001, Math.Max(0.001, Math.Min(width, height) * 0.45 / _lineCount));
        _pour = preset.EndsWith("Pour", StringComparison.Ordinal);
        double Guide(string name, double fallback)
        {
            var parts = adjustments?.LastOrDefault(value => value.Name == name)?.Formula.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            return parts is ["val", var number] && double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value)
                ? value : fallback;
        }
        _ring = preset is "textRingInside" or "textRingOutside";
        if (_ring)
        {
            // DrawingML uses two equal ellipses with vertically separated centers.
            var ratio = Math.Clamp(Guide("adj", 60000) / 100000, 0.5, 0.99);
            var rx = Math.Max(0.001, width / 2);
            var ry = Math.Max(0.001, ratio * height / 2);
            _ringHeight = height * (1 - ratio);
            var direction = preset == "textRingInside" ? 1 : -1;
            for (var i = 0; i <= Samples; i++)
            {
                var angle = Math.PI + direction * 2 * Math.PI * i / Samples;
                var radius = 1 / Math.Sqrt(Math.Pow(Math.Cos(angle) / rx, 2) + Math.Pow(Math.Sin(angle) / ry, 2));
                _points[i] = (width / 2 + radius * Math.Cos(angle), height / 2 + radius * Math.Sin(angle));
                if (i > 0) _distances[i] = _distances[i - 1] + Distance(_points[i - 1], _points[i]);
            }
            return;
        }
        var down = preset is "textArchDown" or "textArchDownPour";
        var circle = preset is "textCircle" or "textCirclePour";
        var degrees = Math.Clamp(Guide(_pour ? "adj1" : "adj", down ? 0 : 10800000), 0, 21599999) / 60000;
        _ratio = Math.Clamp(Guide("adj2", down ? 25000 : 50000) / 100000, 0, 0.99);
        static double PositiveTurn(double angle)
        {
            var value = (angle % 360 + 360) % 360;
            return value < 0.00001 ? 360 : value;
        }
        var start = down ? 180 - degrees : degrees;
        var sweep = circle ? PositiveTurn(360 - 2 * degrees) : PositiveTurn(180 - 2 * degrees);
        if (down) sweep = -sweep;
        for (var i = 0; i <= Samples; i++)
        {
            var angle = (start + sweep * i / Samples) * Math.PI / 180;
            var rx = Math.Max(0.001, (width - (_pour ? 0 : _glyphHeight * _lineCount)) / 2);
            var ry = Math.Max(0.001, (height - (_pour ? 0 : _glyphHeight * _lineCount)) / 2);
            var radius = 1 / Math.Sqrt(Math.Pow(Math.Cos(angle) / rx, 2) + Math.Pow(Math.Sin(angle) / ry, 2));
            var factor = _pour ? (1 + _ratio) / 2 : 1;
            _points[i] = (width / 2 + factor * radius * Math.Cos(angle), height / 2 + factor * radius * Math.Sin(angle));
            if (i > 0) _distances[i] = _distances[i - 1] + Distance(_points[i - 1], _points[i]);
        }
    }

    public double Length => _distances[Samples];

    public (double X, double Y, double Angle, double Height) Baseline(double fraction, double baselineFraction, int lineIndex = 0)
    {
        var distance = Math.Clamp(fraction, 0, 1) * Length;
        var index = Array.BinarySearch(_distances, distance);
        if (index < 0) index = ~index - 1;
        index = Math.Clamp(index, 0, Samples - 1);
        var segment = _distances[index + 1] - _distances[index];
        var t = segment > 0 ? (distance - _distances[index]) / segment : 0;
        var a = _points[index];
        var b = _points[index + 1];
        var x = a.X + (b.X - a.X) * t;
        var y = a.Y + (b.Y - a.Y) * t;
        var angle = Math.Atan2(b.Y - a.Y, b.X - a.X);
        var nx = -Math.Sin(angle);
        var ny = Math.Cos(angle);
        var lineFraction = (Math.Clamp(lineIndex, 0, _lineCount - 1) + Math.Clamp(baselineFraction, 0, 1)) / _lineCount;
        if (_ring)
            return (x, y + (lineFraction - 0.5) * _ringHeight, angle, _ringHeight / _lineCount);
        var height = _glyphHeight;
        if (_pour)
        {
            var dx = (x - _width / 2) * 2 / (1 + _ratio);
            var dy = (y - _height / 2) * 2 / (1 + _ratio);
            height = Math.Abs((dx * nx + dy * ny) * (1 - _ratio));
        }
        var offset = _pour ? (lineFraction - 0.5) * height :
            (lineFraction - 0.5) * height * _lineCount;
        return (x + nx * offset, y + ny * offset, angle, _pour ? height / _lineCount : height);
    }

    private static double Distance((double X, double Y) a, (double X, double Y) b) =>
        Math.Sqrt(Math.Pow(b.X - a.X, 2) + Math.Pow(b.Y - a.Y, 2));
}
