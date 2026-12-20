using Free.Shared.Drawing.ConditionalFormatting;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

using Free.Shared.Drawing;
using FreeX.App.Presentation.ConditionalFormatting;
using FreeX.App.Presentation.Filtering;
using FreeX.Core.Model;

namespace FreeX.App.Host;

/// <summary>Builds the same conditional-format icon glyphs used by the shared icon-set renderer.</summary>
internal static class AutoFilterIconGlyphFactory
{
    private const double GlyphSize = 18;
    private const double OutlineThickness = 0.75;
    private const double WhiteThinThickness = 1.2;
    private const double WhiteMediumThickness = 1.4;

    private static readonly Brush OutlineBrush = CreateFrozenBrush(96, 96, 96);

    public static Canvas Create(AutoFilterIconOption option)
    {
        var canvas = new Canvas
        {
            Width = GlyphSize,
            Height = GlyphSize,
            IsHitTestVisible = false
        };

        if (option.IsNoIcon)
            return canvas;

        var iconCount = ConditionalFormatIconSetCatalog.GetIconCount(option.IconSet);
        var instruction = ConditionalFormatCellRenderPlanner.PlanIcon(
            new ConditionalFormatIcon(option.IconSet, option.IconId, iconCount, ShowValue: false));
        if (instruction is not { } icon)
            return canvas;

        var fill = CreateIconBrush(icon.ColorHex);
        var operations = ConditionalIconGlyphGeometry.Build(
            icon.GlyphKind,
            icon.IconIndex,
            icon.IconCount,
            0,
            0,
            GlyphSize,
            GlyphSize,
            icon.IsAlternateGlyphVariant);

        foreach (var operation in operations)
            AddOperation(canvas, operation, fill);

        return canvas;
    }

    private static void AddOperation(Canvas canvas, CfGlyphOp operation, Brush iconFill)
    {
        switch (operation.Kind)
        {
            case CfGlyphPrimitiveKind.Ellipse:
            {
                var ellipse = new Ellipse
                {
                    Width = operation.RadiusX * 2,
                    Height = operation.RadiusY * 2,
                    Fill = Fill(operation.Fill, iconFill)
                };
                SetStroke(ellipse, operation.Stroke);
                Canvas.SetLeft(ellipse, operation.Center.X - operation.RadiusX);
                Canvas.SetTop(ellipse, operation.Center.Y - operation.RadiusY);
                canvas.Children.Add(ellipse);
                break;
            }
            case CfGlyphPrimitiveKind.Line:
            {
                var line = new Line
                {
                    X1 = operation.Points[0].X,
                    Y1 = operation.Points[0].Y,
                    X2 = operation.Points[1].X,
                    Y2 = operation.Points[1].Y
                };
                SetStroke(line, operation.Stroke);
                canvas.Children.Add(line);
                break;
            }
            case CfGlyphPrimitiveKind.Box:
            {
                var rectangle = new Rectangle
                {
                    Width = operation.Rect.Width,
                    Height = operation.Rect.Height,
                    Fill = Fill(operation.Fill, iconFill)
                };
                SetStroke(rectangle, operation.Stroke);
                Canvas.SetLeft(rectangle, operation.Rect.X);
                Canvas.SetTop(rectangle, operation.Rect.Y);
                canvas.Children.Add(rectangle);
                break;
            }
            case CfGlyphPrimitiveKind.StarFillFraction:
                AddStar(canvas, operation, iconFill);
                break;
            case CfGlyphPrimitiveKind.Pie:
                AddPath(canvas, PieGeometry(operation), operation, iconFill);
                break;
            case CfGlyphPrimitiveKind.Polyline:
                AddPath(canvas, PolylineGeometry(operation.Points, closed: false), operation, iconFill);
                break;
            case CfGlyphPrimitiveKind.Polygon:
                AddPath(canvas, PolylineGeometry(operation.Points, closed: true), operation, iconFill);
                break;
        }
    }

    private static void AddStar(Canvas canvas, CfGlyphOp operation, Brush iconFill)
    {
        var plan = ConditionalIconGlyphGeometry.PlanStarFill(operation);
        var star = PolylineGeometry(plan.Points, closed: true);
        if (plan.ShouldFill)
        {
            var fill = new Path
            {
                Data = star,
                Fill = iconFill,
                Clip = plan.RequiresClip
                    ? new RectangleGeometry(new Rect(
                        plan.ClipRect.X,
                        plan.ClipRect.Y,
                        Math.Max(0, plan.ClipRect.Width),
                        plan.ClipRect.Height))
                    : null
            };
            canvas.Children.Add(fill);
        }

        canvas.Children.Add(new Path
        {
            Data = star,
            Fill = Brushes.Transparent,
            Stroke = Stroke(operation.Stroke),
            StrokeThickness = StrokeThickness(operation.Stroke)
        });
    }

    private static void AddPath(Canvas canvas, Geometry geometry, CfGlyphOp operation, Brush iconFill)
    {
        canvas.Children.Add(new Path
        {
            Data = geometry,
            Fill = Fill(operation.Fill, iconFill),
            Stroke = Stroke(operation.Stroke),
            StrokeThickness = StrokeThickness(operation.Stroke)
        });
    }

    private static Geometry PolylineGeometry(IReadOnlyList<LayoutPoint> points, bool closed)
    {
        var figure = new PathFigure
        {
            StartPoint = new Point(points[0].X, points[0].Y),
            IsClosed = closed,
            IsFilled = closed
        };
        for (var index = 1; index < points.Count; index++)
            figure.Segments.Add(new LineSegment(new Point(points[index].X, points[index].Y), isStroked: true));

        var geometry = new PathGeometry();
        geometry.Figures.Add(figure);
        geometry.Freeze();
        return geometry;
    }

    private static Geometry PieGeometry(CfGlyphOp operation)
    {
        var figure = new PathFigure
        {
            StartPoint = new Point(operation.Center.X, operation.Center.Y),
            IsClosed = true,
            IsFilled = true
        };
        figure.Segments.Add(new LineSegment(
            new Point(operation.Points[0].X, operation.Points[0].Y), isStroked: true));
        figure.Segments.Add(new ArcSegment(
            new Point(operation.Points[1].X, operation.Points[1].Y),
            new Size(operation.RadiusX, operation.RadiusY),
            rotationAngle: 0,
            isLargeArc: operation.LargeArc,
            sweepDirection: SweepDirection.Clockwise,
            isStroked: true));

        var geometry = new PathGeometry();
        geometry.Figures.Add(figure);
        geometry.Freeze();
        return geometry;
    }

    private static Brush? Fill(CfGlyphFill fill, Brush iconFill) => fill switch
    {
        CfGlyphFill.Icon => iconFill,
        CfGlyphFill.White => Brushes.White,
        _ => null
    };

    private static void SetStroke(Shape shape, CfGlyphStroke stroke)
    {
        shape.Stroke = Stroke(stroke);
        shape.StrokeThickness = StrokeThickness(stroke);
    }

    private static Brush? Stroke(CfGlyphStroke stroke) => stroke switch
    {
        CfGlyphStroke.Outline => OutlineBrush,
        CfGlyphStroke.WhiteThin or CfGlyphStroke.WhiteMedium => Brushes.White,
        _ => null
    };

    private static double StrokeThickness(CfGlyphStroke stroke) => stroke switch
    {
        CfGlyphStroke.Outline => OutlineThickness,
        CfGlyphStroke.WhiteThin => WhiteThinThickness,
        CfGlyphStroke.WhiteMedium => WhiteMediumThickness,
        _ => 0
    };

    private static Brush CreateIconBrush(string colorHex)
    {
        var color = (Color)ColorConverter.ConvertFromString(colorHex)!;
        return CreateFrozenBrush(color.R, color.G, color.B);
    }

    private static SolidColorBrush CreateFrozenBrush(byte red, byte green, byte blue)
    {
        var brush = new SolidColorBrush(Color.FromRgb(red, green, blue));
        brush.Freeze();
        return brush;
    }
}
