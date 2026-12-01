using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Free.Shared.Drawing;
using FreeX.App.Presentation.Charts;
using FreeX.App.Presentation.Rendering;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Charts;

/// <summary>Builds native Avalonia brushes from theme-resolved chart series fill plans.</summary>
internal static class ChartSeriesFillBrush
{
    private static readonly ConditionalWeakTable<ImageBrush, BitmapBrushLifetime> s_bitmapBrushLifetimes = new();

    public static IBrush? Build(ChartSeriesFillPlan plan, double opacity = 1)
    {
        ArgumentNullException.ThrowIfNull(plan);
        opacity = double.IsFinite(opacity) ? Math.Clamp(opacity, 0, 1) : 1;
        if (opacity <= 0)
            return Brushes.Transparent;

        if (plan.Gradient is { } gradient)
        {
            if (opacity < 1)
            {
                gradient = gradient with
                {
                    Stops = gradient.Stops
                        .Select(stop => stop with { Opacity = Math.Clamp(stop.Opacity * opacity, 0, 1) })
                        .ToArray(),
                };
            }
            return BuildGradient(gradient);
        }
        if (plan.Pattern is { } pattern)
        {
            if (opacity < 1)
            {
                pattern = pattern with
                {
                    ForegroundOpacity = Math.Clamp(pattern.ForegroundOpacity * opacity, 0, 1),
                    BackgroundOpacity = Math.Clamp(pattern.BackgroundOpacity * opacity, 0, 1),
                };
            }
            return BuildPattern(pattern);
        }
        return null;
    }

    private static IBrush? BuildGradient(ChartSeriesGradientFill gradient)
    {
        if (gradient.Stops.Count == 0)
            return null;

        if (gradient.Type == CellGradientFillType.Path)
        {
            const int size = 128;
            const int sourceStride = size * 4;
            var sourcePixels = ChartSeriesPathGradientRasterizer.RasterizePbgra32(gradient, size, size, sourceStride);
            var bitmap = new WriteableBitmap(
                new PixelSize(size, size),
                new Vector(96, 96),
                PixelFormats.Bgra8888,
                AlphaFormat.Premul);
            using (var framebuffer = bitmap.Lock())
            {
                for (var y = 0; y < size; y++)
                {
                    Marshal.Copy(
                        sourcePixels,
                        y * sourceStride,
                        IntPtr.Add(framebuffer.Address, y * framebuffer.RowBytes),
                        sourceStride);
                }
            }

            var imageBrush = new ImageBrush(bitmap) { Stretch = Stretch.Fill };
            s_bitmapBrushLifetimes.Add(imageBrush, new BitmapBrushLifetime(bitmap));
            return imageBrush;
        }

        var geometry = CellFillMaterializationPlanner.PlanGradient(
            new CellGradientFill
            {
                Type = gradient.Type,
                Degree = gradient.Degree,
                Left = gradient.Left,
                Right = gradient.Right,
                Top = gradient.Top,
                Bottom = gradient.Bottom,
                Stops = gradient.Stops.Select(stop => new CellGradientStop(stop.Offset, stop.Color)).ToArray(),
            },
            EmptyCellGradientBehavior.Materialize);
        if (geometry is null)
            return null;

        if (geometry.Kind == CellFillBackgroundKind.RadialGradient)
        {
            var brush = new RadialGradientBrush
            {
                Center = new RelativePoint(geometry.Center.X, geometry.Center.Y, RelativeUnit.Relative),
                GradientOrigin = new RelativePoint(geometry.Origin.X, geometry.Origin.Y, RelativeUnit.Relative),
                RadiusX = new RelativeScalar(geometry.RadiusX, RelativeUnit.Relative),
                RadiusY = new RelativeScalar(geometry.RadiusY, RelativeUnit.Relative),
                SpreadMethod = GradientSpreadMethod.Pad,
            };
            foreach (var stop in gradient.Stops.OrderBy(stop => stop.Offset))
                brush.GradientStops.Add(new GradientStop(ToColor(stop.Color, stop.Opacity), stop.Offset));
            return brush;
        }

        var linearBrush = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(geometry.Start.X, geometry.Start.Y, RelativeUnit.Relative),
            EndPoint = new RelativePoint(geometry.End.X, geometry.End.Y, RelativeUnit.Relative),
            SpreadMethod = GradientSpreadMethod.Pad,
        };
        foreach (var stop in gradient.Stops.OrderBy(stop => stop.Offset))
            linearBrush.GradientStops.Add(new GradientStop(ToColor(stop.Color, stop.Opacity), stop.Offset));
        return linearBrush;
    }

    private static IBrush BuildPattern(ChartSeriesPatternFill pattern)
    {
        var tileWidth = Math.Max(1, pattern.Recipe.TileWidth);
        var tileHeight = Math.Max(1, pattern.Recipe.TileHeight);
        var drawing = new DrawingGroup();

        foreach (var primitive in pattern.Recipe.Primitives)
        {
            var (color, opacity) = primitive.ColorRole == DrawingMlPatternFillColorRole.Foreground
                ? (pattern.Foreground, pattern.ForegroundOpacity)
                : (pattern.Background, pattern.BackgroundOpacity);
            if (color is not { } resolvedColor || opacity <= 0)
                continue;

            var brush = new SolidColorBrush(ToColor(resolvedColor, opacity));
            switch (primitive)
            {
                case DrawingMlPatternFillRectangle rectangle:
                    drawing.Children.Add(new GeometryDrawing
                    {
                        Brush = brush,
                        Geometry = new RectangleGeometry(new Rect(rectangle.X, rectangle.Y, rectangle.Width, rectangle.Height)),
                    });
                    break;
                case DrawingMlPatternFillLine line:
                    drawing.Children.Add(new GeometryDrawing
                    {
                        Pen = new Pen(brush, Math.Max(0.1, line.StrokeWidth)),
                        Geometry = new LineGeometry(
                            new Point(line.Start.X, line.Start.Y),
                            new Point(line.End.X, line.End.Y)),
                    });
                    break;
                case DrawingMlPatternFillEllipse ellipse:
                    drawing.Children.Add(new GeometryDrawing
                    {
                        Brush = brush,
                        Geometry = new EllipseGeometry(
                            new Rect(
                                ellipse.CenterX - ellipse.RadiusX,
                                ellipse.CenterY - ellipse.RadiusY,
                                ellipse.RadiusX * 2,
                                ellipse.RadiusY * 2)),
                    });
                    break;
            }
        }

        return new DrawingBrush(drawing)
        {
            TileMode = TileMode.Tile,
            DestinationRect = new RelativeRect(0, 0, tileWidth, tileHeight, RelativeUnit.Absolute),
            SourceRect = new RelativeRect(0, 0, 1, 1, RelativeUnit.Relative),
        };
    }

    private static Color ToColor(CellColor color, double opacity)
    {
        var alpha = (byte)Math.Clamp(Math.Round(Math.Clamp(opacity, 0, 1) * byte.MaxValue), 0, byte.MaxValue);
        return Color.FromArgb(alpha, color.R, color.G, color.B);
    }

    private sealed class BitmapBrushLifetime(WriteableBitmap bitmap)
    {
        ~BitmapBrushLifetime()
        {
            try
            {
                bitmap.Dispose();
            }
            catch
            {
                // Finalizer cleanup must not bring down the process if Avalonia has already
                // released the platform bitmap during shutdown.
            }
        }
    }
}
