using Avalonia;
using Avalonia.Media;

namespace FreeW.App.Avalonia.Editing;

internal static class SmartArtNodeShadowRenderer
{
    // WPF's DropShadowEffect defaults to a 315-degree direction.
    private static double Offset(double depth) => Math.Max(0, depth) / Math.Sqrt(2);

    internal static BoxShadows BoxShadow(double opacity, double blur, double depth)
    {
        if (opacity <= 0)
            return default;

        var offset = Offset(depth);
        return new BoxShadows(new BoxShadow
        {
            OffsetX = offset,
            OffsetY = offset,
            Blur = Math.Max(0, blur),
            Color = ShadowColor(opacity)
        });
    }

    internal static void DrawPolygon(DrawingContext context, Geometry geometry, double opacity, double blur, double depth)
    {
        if (opacity <= 0)
            return;

        var offset = Offset(depth);
        using var translation = context.PushTransform(Matrix.CreateTranslation(offset, offset));
        if (blur <= 0)
        {
            context.DrawGeometry(new SolidColorBrush(ShadowColor(opacity)), null, geometry);
            return;
        }

        // Avalonia exposes native blurred shadows for rectangles. For arbitrary paths,
        // approximate the outside falloff with nested round strokes, from faint to dark.
        const int steps = 8;
        var accumulated = 0d;
        for (var step = steps; step >= 1; step--)
        {
            var distance = blur * 1.5 * step / steps;
            var target = Math.Clamp(opacity, 0, 1) * 0.5 * Math.Exp(-2 * Math.Pow(distance / blur, 2));
            var layerOpacity = (target - accumulated) / (1 - accumulated);
            var brush = new SolidColorBrush(ShadowColor(layerOpacity));
            context.DrawGeometry(brush, new Pen(brush, distance * 2, lineJoin: PenLineJoin.Round), geometry);
            accumulated = target;
        }

        var interior = (Math.Clamp(opacity, 0, 1) - accumulated) / (1 - accumulated);
        context.DrawGeometry(new SolidColorBrush(ShadowColor(interior)), null, geometry);
    }

    internal static void DrawOutline(DrawingContext context, Geometry geometry, double opacity, double blur, double depth, double thickness)
    {
        if (opacity <= 0 || thickness <= 0)
            return;

        var offset = Offset(depth);
        using var translation = context.PushTransform(Matrix.CreateTranslation(offset, offset));
        if (blur <= 0)
        {
            var brush = new SolidColorBrush(ShadowColor(opacity));
            context.DrawGeometry(null, new Pen(brush, thickness, lineJoin: PenLineJoin.Round), geometry);
            return;
        }

        const int steps = 8;
        var accumulated = 0d;
        for (var step = steps; step >= 1; step--)
        {
            var distance = blur * 1.5 * step / steps;
            var target = Math.Clamp(opacity, 0, 1) * 0.5 * Math.Exp(-2 * Math.Pow(distance / blur, 2));
            var brush = new SolidColorBrush(ShadowColor((target - accumulated) / (1 - accumulated)));
            context.DrawGeometry(null, new Pen(brush, thickness + distance * 2, lineJoin: PenLineJoin.Round), geometry);
            accumulated = target;
        }

        var core = new SolidColorBrush(ShadowColor((Math.Clamp(opacity, 0, 1) - accumulated) / (1 - accumulated)));
        context.DrawGeometry(null, new Pen(core, thickness, lineJoin: PenLineJoin.Round), geometry);
    }

    private static Color ShadowColor(double opacity) =>
        Color.FromArgb((byte)Math.Round(255 * Math.Clamp(opacity, 0, 1)), 0, 0, 0);
}
