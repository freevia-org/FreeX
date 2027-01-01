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
            var anchor = new LayoutPoint(box.Anchor.X + dx, box.Anchor.Y + dy);
            moved ??= layout.DataLabels.ToList();
            moved[i] = box with
            {
                Anchor = anchor,
                Bounds = target,
                LeaderLinePoints = MoveLeader(box, anchor)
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

    private static IReadOnlyList<LayoutPoint>? MoveLeader(DataLabelBox box, LayoutPoint anchor)
    {
        if (box.LeaderLinePoints is not { Count: >= 2 } points || anchor == box.Anchor)
            return box.LeaderLinePoints;

        // Keep the slice attachment fixed and reconnect the horizontal end to the moved label.
        var start = points[0];
        var end = points[^1];
        var gap = Math.Abs(box.Anchor.X - end.X);
        var direction = anchor.X >= start.X ? 1 : -1;
        var target = new LayoutPoint(anchor.X - direction * gap, anchor.Y);
        if (points.Count == 2)
            return [start, target];

        var horizontalLength = Math.Abs(end.X - points[^2].X);
        var elbowLength = Math.Min(horizontalLength, Math.Abs(target.X - start.X));
        var elbow = new LayoutPoint(target.X - direction * elbowLength, target.Y);
        return [start, elbow, target];
    }
}
