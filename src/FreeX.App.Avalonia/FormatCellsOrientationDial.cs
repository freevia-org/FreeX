using System.Globalization;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace FreeX.App.Avalonia;

/// <summary>
/// Interactive orientation protractor used by Format Cells. Positive angles tilt text
/// counterclockwise, matching the cell-format convention. The degree field remains available
/// for exact entry and for the OOXML stacked-text value 255.
/// </summary>
public sealed class FormatCellsOrientationDial : Control
{
    private const int MinimumAngle = -90;
    private const int MaximumAngle = 90;
    private const int StackedTextAngle = 255;
    private static readonly IBrush GuideBrush = new SolidColorBrush(Color.FromRgb(0x9A, 0xA1, 0xA9));
    private static readonly IBrush ForegroundBrush = new SolidColorBrush(Color.FromRgb(0x19, 0x1F, 0x28));
    private static readonly IBrush AccentBrush = new SolidColorBrush(Color.FromRgb(0x0F, 0x6D, 0x8C));

    private int _angle;
    private bool _isDragging;

    public event EventHandler<int>? AngleChanged;

    public int Angle
    {
        get => _angle;
        set
        {
            var coerced = value == StackedTextAngle ? value : Math.Clamp(value, MinimumAngle, MaximumAngle);
            if (_angle == coerced)
                return;

            _angle = coerced;
            InvalidateVisual();
            AngleChanged?.Invoke(this, coerced);
        }
    }

    public FormatCellsOrientationDial()
    {
        Focusable = true;
        KeyboardNavigation.SetIsTabStop(this, true);
    }

    /// <summary>Maps a position in the control's coordinate space to Excel's -90..90 degree arc.</summary>
    public void SetAngleFromPointer(Point position)
    {
        var width = Bounds.Width;
        var height = Bounds.Height;
        if (width <= 0 || height <= 0)
            return;

        var centerX = width / 2;
        var baselineY = height - 16;
        var dx = position.X - centerX;
        var dy = position.Y - baselineY;
        var degrees = Math.Atan2(-dx, -dy) * 180 / Math.PI;
        Angle = (int)Math.Round(Math.Clamp(degrees, MinimumAngle, MaximumAngle), MidpointRounding.AwayFromZero);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);

        var width = Bounds.Width;
        var height = Bounds.Height;
        if (width <= 0 || height <= 0)
            return;

        var centerX = width / 2;
        var baselineY = height - 16;
        var radius = Math.Max(1, Math.Min(width / 2 - 12, height - 25));
        var arcPen = new Pen(GuideBrush, 1);
        var indicatorPen = new Pen(AccentBrush, 1.5);

        // Keep the entire dial surface hit-testable so a user can drag from any point within it.
        context.FillRectangle(Brushes.Transparent, new Rect(0, 0, width, height));

        var arc = new StreamGeometry();
        using (var geometry = arc.Open())
        {
            geometry.BeginFigure(PointOnArc(-90, centerX, baselineY, radius), isFilled: false);
            for (var angle = -85; angle <= 90; angle += 5)
                geometry.LineTo(PointOnArc(angle, centerX, baselineY, radius));
            geometry.EndFigure(isClosed: false);
        }

        context.DrawGeometry(null, arcPen, arc);
        context.DrawLine(arcPen, new Point(centerX - radius, baselineY), new Point(centerX + radius, baselineY));

        foreach (var tickAngle in new[] { -90, -60, -30, 0, 30, 60, 90 })
        {
            var point = PointOnArc(tickAngle, centerX, baselineY, radius);
            var dx = point.X - centerX;
            var dy = point.Y - baselineY;
            var length = Math.Sqrt(dx * dx + dy * dy);
            if (length > 0)
                context.DrawLine(arcPen, point, new Point(point.X + dx / length * 5, point.Y + dy / length * 5));
        }

        var visualAngle = _angle == StackedTextAngle ? 0 : _angle;
        var indicator = PointOnArc(visualAngle, centerX, baselineY, radius);
        context.DrawLine(indicatorPen, new Point(centerX, baselineY), indicator);
        context.DrawEllipse(AccentBrush, indicatorPen, indicator, 4, 4);

        var sample = _angle == StackedTextAngle ? "T\nE\nX\nT" : "Text";
        var formatted = new FormattedText(
            sample,
            CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            Typeface.Default,
            12,
            ForegroundBrush)
        {
            TextAlignment = TextAlignment.Center,
        };
        var sampleCenterY = baselineY - radius * 0.48;
        var radians = -visualAngle * Math.PI / 180;
        using (context.PushTransform(Matrix.CreateTranslation(-centerX, -sampleCenterY)
            * Matrix.CreateRotation(radians)
            * Matrix.CreateTranslation(centerX, sampleCenterY)))
        {
            context.DrawText(formatted, new Point(centerX - formatted.Width / 2, sampleCenterY - formatted.Height / 2));
        }

        if (IsFocused)
            context.DrawRectangle(null, new Pen(AccentBrush, 1), new Rect(1, 1, width - 2, height - 2));
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;

        Focus();
        e.Pointer.Capture(this);
        _isDragging = true;
        SetAngleFromPointer(e.GetPosition(this));
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_isDragging && e.Pointer.Captured == this && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            SetAngleFromPointer(e.GetPosition(this));
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_isDragging)
        {
            _isDragging = false;
            e.Pointer.Capture(null);
        }

        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        _isDragging = false;
        base.OnPointerCaptureLost(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        var step = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? 15 : 1;
        var current = _angle == StackedTextAngle ? 0 : _angle;
        switch (e.Key)
        {
            case Key.Left:
                Angle = current + step;
                e.Handled = true;
                break;
            case Key.Right:
                Angle = current - step;
                e.Handled = true;
                break;
            case Key.Home:
                Angle = 0;
                e.Handled = true;
                break;
        }
    }

    private static Point PointOnArc(int angle, double centerX, double baselineY, double radius)
    {
        var radians = angle * Math.PI / 180;
        return new Point(centerX - Math.Sin(radians) * radius, baselineY - Math.Cos(radians) * radius);
    }
}
