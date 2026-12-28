using FreeX.App.Presentation.Text;

namespace FreeX.App.Presentation.Charts;

/// <summary>Measures custom label runs using their authored fonts before placing the label.</summary>
public static class ChartDataLabelMeasure
{
    public static TextSize Measure(ChartLayoutRequest request, string text, int seriesIndex, int pointIndex, double fontSize)
    {
        var format = request.Chart.PointDataLabelFormats.LastOrDefault(item =>
            item.SeriesIndex == seriesIndex && item.PointIndex == pointIndex);
        var runs = ChartAxisTitleRuns.ReadStyledDataLabel(format?.CustomTextXml, text, request.Theme);
        if (runs is null)
            return request.TextMeasurer.Measure(text, null, fontSize, false, false);

        var defaultHeight = request.TextMeasurer.Measure("M", null, fontSize, false, false).Height;
        double width = 0, height = 0, lineWidth = 0, lineHeight = 0;
        foreach (var run in runs)
        {
            var parts = run.Text.Split('\n');
            for (var index = 0; index < parts.Length; index++)
            {
                if (index > 0)
                {
                    width = Math.Max(width, lineWidth);
                    height += Math.Max(defaultHeight, lineHeight);
                    lineWidth = lineHeight = 0;
                }
                if (parts[index].Length == 0)
                    continue;
                var size = request.TextMeasurer.Measure(parts[index], run.FontFamily,
                    run.FontSize ?? fontSize, run.Bold == true, run.Italic == true);
                lineWidth += size.Width;
                lineHeight = Math.Max(lineHeight, size.Height + Math.Abs(run.Baseline / 100000d * (run.FontSize ?? fontSize)));
            }
        }
        return new TextSize(Math.Max(width, lineWidth), height + Math.Max(defaultHeight, lineHeight));
    }
}
