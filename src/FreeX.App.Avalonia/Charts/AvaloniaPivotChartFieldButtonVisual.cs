using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using FreeX.Core.Model;
using FreeX.App.Presentation.Charts;

namespace FreeX.App.Avalonia.Charts;

/// <summary>Noninteractive field labels for printed and copied charts.</summary>
internal static class AvaloniaPivotChartFieldButtonVisual
{
    public static StackPanel? Create(ChartModel chart)
    {
        var labels = PivotChartFieldButtonPlanner.Labels(chart);
        if (labels.Count == 0)
            return null;

        var panel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = PivotChartFieldButtonPlanner.Gap,
            IsHitTestVisible = false,
        };
        foreach (var label in labels)
        {
            panel.Children.Add(new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(242, 242, 242)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(128, 128, 128)),
                BorderThickness = new Thickness(PivotChartFieldButtonPlanner.BorderThickness),
                Padding = new Thickness(PivotChartFieldButtonPlanner.HorizontalPadding, PivotChartFieldButtonPlanner.VerticalPadding),
                Child = new TextBlock
                {
                    Text = label,
                    FontSize = PivotChartFieldButtonPlanner.FontSize,
                    Foreground = new SolidColorBrush(Color.FromRgb(64, 64, 64)),
                },
            });
        }
        return panel;
    }
}
