using FreeX.Core.Model;

namespace FreeX.App.Presentation.Sparklines;

/// <summary>Resolves line-sparkline marker colors by source index for screen and print rendering.</summary>
public static class SparklineLineMarkerColorPlanner
{
    private static readonly CellColor DefaultMarker = new(33, 115, 70);
    private static readonly CellColor DefaultExtreme = new(216, 0, 0);
    private static readonly CellColor DefaultNegative = new(192, 0, 0);
    private const double ExtremeTolerance = 1e-10;

    public static IReadOnlyList<CellColor?> Resolve(SparklineModel model, IReadOnlyList<double> values)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(values);
        var first = -1;
        var last = -1;
        var minimum = double.PositiveInfinity;
        var maximum = double.NegativeInfinity;
        for (var index = 0; index < values.Count; index++)
        {
            if (!double.IsFinite(values[index]))
                continue;
            if (first < 0)
                first = index;
            last = index;
            minimum = Math.Min(minimum, values[index]);
            maximum = Math.Max(maximum, values[index]);
        }

        var colors = new CellColor?[values.Count];
        for (var index = 0; index < values.Count; index++)
        {
            var value = values[index];
            if (!double.IsFinite(value))
                continue;
            CellColor? color = model.ShowMarkers ? model.MarkersColor ?? DefaultMarker : null;
            if (model.ShowNegativePoints && value < 0) color = model.NegativeColor ?? DefaultNegative;
            if (model.ShowFirstPoint && index == first) color = model.FirstPointColor ?? DefaultMarker;
            if (model.ShowLastPoint && index == last) color = model.LastPointColor ?? DefaultMarker;
            if (model.ShowLowPoint && Math.Abs(value - minimum) < ExtremeTolerance) color = model.LowPointColor ?? DefaultExtreme;
            if (model.ShowHighPoint && Math.Abs(value - maximum) < ExtremeTolerance) color = model.HighPointColor ?? DefaultExtreme;
            colors[index] = color;
        }
        return colors;
    }
}
