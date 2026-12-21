using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Media;
using FreeX.App.Presentation.Charts;

namespace FreeX.App.Avalonia.Charts;

/// <summary>Recolors a newly created print visual without modifying the worksheet chart.</summary>
internal static class AvaloniaChartPrintColors
{
    public static void Apply(Control control, bool blackAndWhite)
    {
        if (blackAndWhite)
            Recolor(control);
    }

    private static void Recolor(Control control)
    {
        switch (control)
        {
            case Shape shape:
                shape.Fill = Neutral(shape.Fill);
                shape.Stroke = Neutral(shape.Stroke);
                break;
            case TextBlock text:
                text.Foreground = Neutral(text.Foreground);
                text.Background = Neutral(text.Background);
                break;
            case Panel panel:
                panel.Background = Neutral(panel.Background);
                foreach (var panelChild in panel.Children)
                    Recolor(panelChild);
                break;
            case Border border:
                border.Background = Neutral(border.Background);
                border.BorderBrush = Neutral(border.BorderBrush);
                if (border.Child is { } child)
                    Recolor(child);
                break;
            case ContentControl { Content: Control contentChild }:
                Recolor(contentChild);
                break;
        }
    }

    private static IBrush? Neutral(IBrush? brush)
    {
        if (brush is not ISolidColorBrush solid)
            return brush;

        var color = solid.Color;
        var gray = ChartPrintColorPolicy.Luminance(color.R, color.G, color.B);
        return new SolidColorBrush(Color.FromArgb(color.A, gray, gray, gray), solid.Opacity);
    }
}
