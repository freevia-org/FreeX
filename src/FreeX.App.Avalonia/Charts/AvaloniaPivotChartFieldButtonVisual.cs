using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Charts;

/// <summary>Noninteractive field labels for printed and copied charts.</summary>
internal static class AvaloniaPivotChartFieldButtonVisual
{
    public static StackPanel? Create(ChartModel chart)
    {
        if (!chart.IsPivotChart || !chart.ShowPivotChartFieldButtons)
            return null;

        var labels = new List<string>();
        if (chart.ShowPivotChartReportFilterButtons)
            labels.Add(string.IsNullOrWhiteSpace(chart.PivotTableName) ? "PivotTable" : chart.PivotTableName);
        if (chart.ShowPivotChartAxisFieldButtons)
            labels.Add("Axis Fields");
        if (chart.ShowPivotChartValueFieldButtons)
            labels.Add("Values");
        if (labels.Count == 0)
            return null;

        var panel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 2,
            IsHitTestVisible = false,
        };
        foreach (var label in labels)
        {
            panel.Children.Add(new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(242, 242, 242)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(128, 128, 128)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(4, 2),
                Child = new TextBlock
                {
                    Text = label,
                    FontSize = 10,
                    Foreground = new SolidColorBrush(Color.FromRgb(64, 64, 64)),
                },
            });
        }
        return panel;
    }
}
