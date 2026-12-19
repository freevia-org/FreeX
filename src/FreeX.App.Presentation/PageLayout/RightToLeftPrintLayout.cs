namespace FreeX.App.Presentation.PageLayout;

/// <summary>Positions printed objects in the worksheet's right-to-left grid.</summary>
internal static class RightToLeftPrintLayout
{
    public static PageContentLayout PositionObjects(PageContentLayout layout, bool isChartsheet)
    {
        var axis = layout.GridBounds.Left + layout.GridBounds.Right;
        LayoutRect Mirror(LayoutRect rect) => rect with { X = axis - rect.Right };
        double Shift(LayoutRect rect) => axis - rect.Right - rect.Left;
        LayoutRect Move(LayoutRect rect, double dx) => rect with { X = rect.X + dx };
        LayoutPoint MovePoint(LayoutPoint point, double dx) => point with { X = point.X + dx };
        ShapeGeometry MoveGeometry(ShapeGeometry geometry, double dx) => new(geometry.Contours.Select(contour =>
            contour with
            {
                Start = MovePoint(contour.Start, dx),
                Segments = contour.Segments.Select(segment => segment with
                {
                    End = MovePoint(segment.End, dx),
                    Control1 = segment.Kind == ShapeSegmentKind.CubicBezier ? MovePoint(segment.Control1, dx) : segment.Control1,
                    Control2 = segment.Kind == ShapeSegmentKind.CubicBezier ? MovePoint(segment.Control2, dx) : segment.Control2
                }).ToArray()
            }).ToArray());

        return layout with
        {
            Charts = isChartsheet ? layout.Charts : layout.Charts.Select(chart =>
            {
                var dx = Shift(chart.Bounds);
                return chart with
                {
                    Bounds = Mirror(chart.Bounds),
                    BodyClip = chart.BodyClip is { } clip ? Mirror(clip) : null,
                    TextOverlays = chart.TextOverlays.Select(text => text with { X = text.X + dx }).ToArray()
                };
            }).ToArray(),
            Pictures = layout.Pictures.Select(picture => picture with
            {
                Bounds = Mirror(picture.Bounds),
                BodyClip = picture.BodyClip is { } clip ? Mirror(clip) : null
            }).ToArray(),
            TextBoxes = layout.TextBoxes.Select(box => box with
            {
                Bounds = Mirror(box.Bounds),
                TextBounds = Move(box.TextBounds, Shift(box.Bounds)),
                BodyClip = box.BodyClip is { } clip ? Mirror(clip) : null
            }).ToArray(),
            Shapes = layout.Shapes.Select(shape =>
            {
                var dx = Shift(shape.Bounds);
                return shape with
                {
                    Bounds = Mirror(shape.Bounds),
                    Geometry = MoveGeometry(shape.Geometry, dx),
                    Arrowheads = shape.Arrowheads.Select(arrow => MoveGeometry(arrow, dx)).ToArray(),
                    BodyClip = Mirror(shape.BodyClip)
                };
            }).ToArray(),
            FormControls = layout.FormControls.Select(control => control with
            {
                Bounds = Mirror(control.Bounds), BodyClip = Mirror(control.BodyClip)
            }).ToArray(),
            OleObjects = layout.OleObjects.Select(ole => ole with
            {
                Bounds = Mirror(ole.Bounds), BodyClip = Mirror(ole.BodyClip)
            }).ToArray(),
            Sparklines = layout.Sparklines.Select(sparkline => sparkline with
            {
                Bounds = Mirror(sparkline.Bounds)
            }).ToArray()
        };
    }
}
