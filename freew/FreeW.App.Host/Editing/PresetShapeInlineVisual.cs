using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FreeW.Core.Model;

namespace FreeW.App.Host.Editing;

/// <summary>
/// WPF projection of an inline shape drawn from an outline (a DrawingML preset or a freeform): the
/// outline path, plus the shape's text centred over it when the shape carries any.
/// </summary>
internal static class PresetShapeInlineVisual
{
    public static FrameworkElement Build(
        Shape shape,
        CustomGeometry outline,
        double widthPx,
        double heightPx,
        Brush fill,
        Brush stroke,
        double strokeThickness,
        FrameworkElement? textVisual = null)
    {
        var path = new System.Windows.Shapes.Path
        {
            Width = widthPx,
            Height = heightPx,
            Data = global::Free.Shared.Drawing.Wpf.WpfShapeGeometryAdapter.ToGeometry(
                global::FreeW.App.Presentation.DocumentView.CustomShapePathPlanner.BuildShapeGeometry(
                    outline,
                    new global::FreeW.App.Presentation.DocumentView.CustomShapePathBounds(0, 0, widthPx, heightPx)),
                FillRule.EvenOdd),
            Fill = fill,
            Stroke = stroke,
            StrokeThickness = strokeThickness,
            StrokeLineJoin = PenLineJoin.Round,
            Stretch = Stretch.None,
        };
        if (!shape.HasText)
            return path;

        var text = textVisual ?? new TextBlock
        {
            Text = shape.PlainText,
            Margin = new Thickness(Math.Min(widthPx, heightPx) * 0.14),
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = System.Windows.TextAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        if (textVisual is null && shape.TextDirection == ShapeTextDirection.Rotate90)
            text.LayoutTransform = new RotateTransform(90);
        else if (textVisual is null && shape.TextDirection == ShapeTextDirection.Rotate270)
            text.LayoutTransform = new RotateTransform(270);

        var grid = new Grid { Width = widthPx, Height = heightPx };
        grid.Children.Add(path);
        grid.Children.Add(text);
        return grid;
    }
}
