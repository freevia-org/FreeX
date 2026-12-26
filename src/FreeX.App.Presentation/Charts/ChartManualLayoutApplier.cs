using Free.Shared.Drawing;

namespace FreeX.App.Presentation.Charts;

/// <summary>Applies per-point manual data-label layouts (dragged labels) to a laid-out chart.</summary>
internal static class ChartManualLayoutApplier
{
    public static ChartLayout ApplyDataLabelOffsets(ChartLayoutRequest request, ChartLayout layout)
    {
        var w = request.ChartWidth;
        var h = request.ChartHeight;
        var formats = request.Chart.PointDataLabelFormats;
        if (!(w > 0) || !(h > 0) || layout.DataLabels.Count == 0 || formats.Count == 0)
            return layout;

        List<DataLabelBox>? moved = null;
        for (var i = 0; i < layout.DataLabels.Count; i++)
        {
            var box = layout.DataLabels[i];
            var format = formats.LastOrDefault(f => f.SeriesIndex == box.SeriesIndex && f.PointIndex == box.PointIndex);
            if (format?.Layout is not { } manual)
                continue;

            // OOXML can specify each coordinate and mode independently. Missing coordinates
            // retain the automatic position on that axis.
            static double Resolve(double? value, string? mode, double extent, double automatic) =>
                value is { } fraction && double.IsFinite(fraction)
                    ? (string.Equals(mode, ChartManualLayoutGeometry.EdgeMode, StringComparison.OrdinalIgnoreCase)
                        ? fraction * extent : automatic + fraction * extent)
                    : automatic;

            var target = ChartManualLayoutGeometry.ClampInside(
                new LayoutRect(
                    Resolve(manual.X, manual.XMode, w, box.Bounds.Left),
                    Resolve(manual.Y, manual.YMode, h, box.Bounds.Top),
                    box.Bounds.Width, box.Bounds.Height),
                w, h);
            var dx = target.Left - box.Bounds.Left;
            var dy = target.Top - box.Bounds.Top;
            moved ??= layout.DataLabels.ToList();
            moved[i] = box with
            {
                Anchor = new LayoutPoint(box.Anchor.X + dx, box.Anchor.Y + dy),
                Bounds = target
            };
        }

        return moved is null
            ? layout
            : new ChartLayout
            {
                Type = layout.Type,
                PlotArea = layout.PlotArea,
                CategoryAxis = layout.CategoryAxis,
                ValueAxis = layout.ValueAxis,
                SecondaryValueAxis = layout.SecondaryValueAxis,
                Radar = layout.Radar,
                Series = layout.Series,
                DeviationBars = layout.DeviationBars,
                StackedSeriesLines = layout.StackedSeriesLines,
                Legend = layout.Legend,
                DataLabels = moved,
                FreeLabels = layout.FreeLabels,
                SurfaceBands = layout.SurfaceBands,
            };
    }
}
