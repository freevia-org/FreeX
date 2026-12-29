using FreeW.Core.Model;

namespace FreeW.App.Presentation.DocumentView;

public enum CustomShapePathCommandKind
{
    LineTo,
    CubicBezierTo
}

public readonly record struct CustomShapePathPoint(double X, double Y);

public sealed record CustomShapePathCommand(
    CustomShapePathCommandKind Kind,
    CustomShapePathPoint Point,
    CustomShapePathPoint? ControlPoint1 = null,
    CustomShapePathPoint? ControlPoint2 = null);

public sealed record CustomShapePathFigure(
    CustomShapePathPoint Start,
    IReadOnlyList<CustomShapePathCommand> Commands,
    bool IsClosed);

public readonly record struct CustomShapePathBounds(
    double X,
    double Y,
    double Width,
    double Height,
    bool InvertY = false);

/// <summary>
/// Interprets FreeW custom-geometry segments into framework-neutral, scaled path figures.
/// Native renderers only project these figures into their own geometry APIs.
/// </summary>
public static class CustomShapePathPlanner
{
    /// <summary>
    /// Projects the planned figures into the portable <see cref="Free.Shared.Drawing.ShapeGeometry"/>
    /// the shared WPF/Avalonia shape adapters consume. Authored free-form paths keep the adapters'
    /// default even-odd fill rule, which is what same-direction hole subpaths rely on.
    /// </summary>
    public static Free.Shared.Drawing.ShapeGeometry BuildShapeGeometry(
        CustomGeometry? geometry,
        CustomShapePathBounds bounds,
        bool filled = true)
    {
        return ToShapeGeometry(Build(geometry, bounds), filled);
    }

    public static CustomShapePathFigure Transform(CustomShapePathFigure figure,
        Func<CustomShapePathPoint, CustomShapePathPoint> map) =>
        new(map(figure.Start), figure.Commands.Select(command => command with
        {
            Point = map(command.Point),
            ControlPoint1 = command.ControlPoint1 is { } c1 ? map(c1) : null,
            ControlPoint2 = command.ControlPoint2 is { } c2 ? map(c2) : null
        }).ToArray(), figure.IsClosed);

    public static Free.Shared.Drawing.ShapeGeometry ToShapeGeometry(
        IEnumerable<CustomShapePathFigure> figures, bool filled = true)
    {
        static Free.Shared.Drawing.LayoutPoint ToLayout(CustomShapePathPoint point) => new(point.X, point.Y);

        var contours = new List<Free.Shared.Drawing.ShapeContour>();
        foreach (var figure in figures)
        {
            var segments = new List<Free.Shared.Drawing.ShapeSegment>(figure.Commands.Count);
            foreach (var command in figure.Commands)
            {
                if (command.Kind == CustomShapePathCommandKind.LineTo)
                {
                    segments.Add(Free.Shared.Drawing.ShapeSegment.LineTo(ToLayout(command.Point)));
                }
                else if (command.ControlPoint1 is { } control1 && command.ControlPoint2 is { } control2)
                {
                    segments.Add(Free.Shared.Drawing.ShapeSegment.BezierTo(
                        ToLayout(control1), ToLayout(control2), ToLayout(command.Point)));
                }
            }

            contours.Add(new Free.Shared.Drawing.ShapeContour(
                ToLayout(figure.Start), segments, figure.IsClosed, filled));
        }

        return new Free.Shared.Drawing.ShapeGeometry(contours);
    }

    public static IReadOnlyList<CustomShapePathFigure> Build(
        CustomGeometry? geometry,
        CustomShapePathBounds bounds)
    {
        if (geometry is null
            || geometry.Segments.Count == 0
            || geometry.Width == 0
            || geometry.Height == 0)
        {
            return [];
        }

        CustomShapePathPoint Map(CustomPoint point)
        {
            var x = bounds.X + point.X / (double)geometry.Width * bounds.Width;
            var normalizedY = point.Y / (double)geometry.Height * bounds.Height;
            var y = bounds.InvertY
                ? bounds.Y + bounds.Height - normalizedY
                : bounds.Y + normalizedY;
            return new CustomShapePathPoint(x, y);
        }

        var figures = new List<CustomShapePathFigure>();
        CustomShapePathPoint? start = null;
        var commands = new List<CustomShapePathCommand>();
        var isClosed = false;

        void Flush()
        {
            if (start is { } figureStart)
                figures.Add(new CustomShapePathFigure(figureStart, commands.ToArray(), isClosed));
            start = null;
            commands.Clear();
            isClosed = false;
        }

        foreach (var segment in geometry.Segments)
        {
            switch (segment.Kind)
            {
                case CustomSegmentKind.MoveTo when segment.Point is { } point:
                    Flush();
                    start = Map(point);
                    break;
                case CustomSegmentKind.LineTo when start is not null && segment.Point is { } point:
                    commands.Add(new CustomShapePathCommand(
                        CustomShapePathCommandKind.LineTo,
                        Map(point)));
                    break;
                case CustomSegmentKind.CubicBezierTo when start is not null
                    && segment.Point is { } point
                    && segment.ControlPoint1 is { } control1
                    && segment.ControlPoint2 is { } control2:
                    commands.Add(new CustomShapePathCommand(
                        CustomShapePathCommandKind.CubicBezierTo,
                        Map(point),
                        Map(control1),
                        Map(control2)));
                    break;
                case CustomSegmentKind.Close when start is not null:
                    isClosed = true;
                    break;
            }
        }

        Flush();
        return figures;
    }
}
