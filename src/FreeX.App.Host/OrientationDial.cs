using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace FreeX.App.Host;

/// <summary>
/// Slider-backed orientation control. It retains Slider's keyboard and UI Automation range
/// behavior while rendering the familiar arc-and-pointer control used by spreadsheet format panes.
/// </summary>
public sealed class OrientationDial : Slider
{
    private bool _dragging;

    public OrientationDial()
    {
        Minimum = -90;
        Maximum = 90;
        IsMoveToPointEnabled = false;
        Focusable = true;
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);

        var width = ActualWidth;
        var height = ActualHeight;
        if (width <= 0 || height <= 0)
            return;

        const double inset = 12;
        var centerX = width / 2;
        var baselineY = height - 14;
        var radius = Math.Min(width / 2 - inset, height - 30);
        if (radius <= 4)
            return;

        var lineBrush = IsEnabled ? SystemColors.ControlTextBrush : SystemColors.GrayTextBrush;
        var pointerBrush = IsEnabled ? SystemColors.HighlightBrush : SystemColors.GrayTextBrush;
        var arcPen = new Pen(lineBrush, 1.4);
        var tickPen = new Pen(lineBrush, 1);

        var arc = new StreamGeometry();
        using (var context = arc.Open())
        {
            var start = PointForAngle(-90, centerX, baselineY, radius);
            context.BeginFigure(start, isFilled: false, isClosed: false);
            context.ArcTo(
                PointForAngle(90, centerX, baselineY, radius),
                new Size(radius, radius),
                rotationAngle: 0,
                isLargeArc: false,
                sweepDirection: SweepDirection.Counterclockwise,
                isStroked: true,
                isSmoothJoin: false);
        }
        arc.Freeze();
        drawingContext.DrawGeometry(null, arcPen, arc);

        for (var angle = -90; angle <= 90; angle += 15)
        {
            var outer = PointForAngle(angle, centerX, baselineY, radius);
            var inner = PointForAngle(angle, centerX, baselineY, radius - (angle % 45 == 0 ? 7 : 4));
            drawingContext.DrawLine(tickPen, outer, inner);
        }

        drawingContext.DrawLine(tickPen, new Point(centerX - 7, baselineY), new Point(centerX + 7, baselineY));
        var pointerEnd = PointForAngle(Math.Clamp(Value, Minimum, Maximum), centerX, baselineY, radius - 4);
        drawingContext.DrawLine(new Pen(pointerBrush, 2), new Point(centerX, baselineY), pointerEnd);
        drawingContext.DrawEllipse(pointerBrush, null, new Point(centerX, baselineY), 2.5, 2.5);
    }

    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (!IsEnabled)
            return;

        Focus();
        _dragging = true;
        CaptureMouse();
        UpdateValueFromPoint(e.GetPosition(this));
        e.Handled = true;
    }

    protected override void OnPreviewMouseMove(MouseEventArgs e)
    {
        if (_dragging && e.LeftButton == MouseButtonState.Pressed)
        {
            UpdateValueFromPoint(e.GetPosition(this));
            e.Handled = true;
            return;
        }

        base.OnPreviewMouseMove(e);
    }

    protected override void OnPreviewMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (_dragging)
        {
            UpdateValueFromPoint(e.GetPosition(this));
            _dragging = false;
            ReleaseMouseCapture();
            e.Handled = true;
            return;
        }

        base.OnPreviewMouseLeftButtonUp(e);
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        _dragging = false;
        base.OnLostMouseCapture(e);
    }

    internal static double AngleForPoint(Point point, double width, double height)
    {
        var centerX = width / 2;
        var baselineY = height - 14;
        var dx = point.X - centerX;
        var dy = baselineY - point.Y;
        if (Math.Abs(dx) < 0.001 && Math.Abs(dy) < 0.001)
            return 0;

        return Math.Clamp(Math.Atan2(dx, dy) * 180 / Math.PI, -90, 90);
    }

    private void UpdateValueFromPoint(Point point)
    {
        Value = Math.Round(AngleForPoint(point, ActualWidth, ActualHeight));
    }

    private static Point PointForAngle(double angle, double centerX, double baselineY, double radius)
    {
        var radians = angle * Math.PI / 180;
        return new Point(
            centerX + radius * Math.Sin(radians),
            baselineY - radius * Math.Cos(radians));
    }
}
