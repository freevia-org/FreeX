using Free.Shared.Drawing;
using FreeX.App.Presentation.Text;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Charts;

public sealed record PivotChartFieldButton(string Text, LayoutRect Bounds);

/// <summary>Field labels and dimensions used when a PivotChart is printed or copied.</summary>
public static class PivotChartFieldButtonPlanner
{
    public const double Inset = 4;
    public const double Gap = 2;
    public const double HorizontalPadding = 4;
    public const double VerticalPadding = 2;
    public const double BorderThickness = 1;
    public const double FontSize = 10;

    public static IReadOnlyList<string> Labels(ChartModel chart)
    {
        if (!chart.IsPivotChart || !chart.ShowPivotChartFieldButtons)
            return [];

        var labels = new List<string>();
        if (chart.ShowPivotChartReportFilterButtons)
            labels.Add(string.IsNullOrWhiteSpace(chart.PivotTableName) ? "PivotTable" : chart.PivotTableName);
        if (chart.ShowPivotChartAxisFieldButtons)
            labels.Add("Axis Fields");
        if (chart.ShowPivotChartValueFieldButtons)
            labels.Add("Values");
        return labels;
    }

    public static IReadOnlyList<PivotChartFieldButton> Build(ChartModel chart, ITextMeasurer measurer)
    {
        var buttons = new List<PivotChartFieldButton>();
        var left = Inset;
        foreach (var label in Labels(chart))
        {
            var size = measurer.Measure(label, null, FontSize, false, false);
            var width = Math.Max(0, size.Width) + 2 * (HorizontalPadding + BorderThickness);
            var height = Math.Max(FontSize, size.Height) + 2 * (VerticalPadding + BorderThickness);
            buttons.Add(new PivotChartFieldButton(label, new LayoutRect(left, Inset, width, height)));
            left += width + Gap;
        }
        return buttons;
    }
}
