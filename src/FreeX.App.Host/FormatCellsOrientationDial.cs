using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace FreeX.App.Host;

/// <summary>
/// Interactive WPF orientation protractor used by Format Cells. Positive angles tilt the text
/// counterclockwise, matching the cell-format convention; the degree field remains available for
/// exact entry and for the OOXML stacked-text value 255.
/// </summary>
public sealed class FormatCellsOrientationDial : FrameworkElement
{
    private const int MinimumAngle = -90;
    private const int MaximumAngle = 90;
    private const int StackedTextAngle = 255;

    public static readonly DependencyProperty AngleProperty = DependencyProperty.Register(
        nameof(Angle),
        typeof(int),
        typeof(FormatCellsOrientationDial),
        new FrameworkPropertyMetadata(
            0,
            FrameworkPropertyMetadataOptions.AffectsRender,
            OnAngleChanged,
            CoerceAngle));

    public delegate void AngleChangedEventHandler(object sender, int angle);

    public event AngleChangedEventHandler? AngleChanged;

    public int Angle
    {
        get => (int)GetValue(AngleProperty);
        set => SetValue(AngleProperty, value);
    }

    public FormatCellsOrientationDial()
    {
        Focusable = true;
        KeyboardNavigation.SetIsTabStop(this, true);
        Cursor = Cursors.Hand;
    }

    /// <summary>Maps a pointer position in this element's coordinates to Excel's -90..90 degree arc.</summary>
    public void SetAngleFromPointer(Point position)
    {
        double width = ActualWidth > 0 ? ActualWidth : RenderSize.Width;
        double height = ActualHeight > 0 ? ActualHeight : RenderSize.Height;
        if (width <= 0 || height <= 0)
            return;

        double centerX = width / 2;
        double baselineY = height - 16;
        double dx = position.X - centerX;
        double dy = position.Y - baselineY;
        double degrees = Math.Atan2(-dx, -dy) * 180 / Math.PI;
        SetCurrentValue(AngleProperty, (int)Math.Round(Math.Clamp(degrees, MinimumAngle, MaximumAngle), MidpointRounding.AwayFromZero));
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);

        double width = RenderSize.Width;
        double height = RenderSize.Height;
        if (width <= 0 || height <= 0)
            return;

        drawingContext.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, width, height));

        double centerX = width / 2;
        double baselineY = height - 16;
        double radius = Math.Max(1, Math.Min(width / 2 - 12, height - 25));
        var arcPen = new Pen(SystemColors.ControlDarkBrush, 1);
        var guidePen = new Pen(SystemColors.ControlDarkBrush, 1);
        var indicatorPen = new Pen(SystemColors.HighlightBrush, 1.5);
        arcPen.Freeze();
        guidePen.Freeze();
        indicatorPen.Freeze();

        var arc = new StreamGeometry();
        using (var context = arc.Open())
        {
            context.BeginFigure(PointOnArc(-90, centerX, baselineY, radius), false, false);
            for (int angle = -85; angle <= 90; angle += 5)
                context.LineTo(PointOnArc(angle, centerX, baselineY, radius), true, false);
        }
        arc.Freeze();
        drawingContext.DrawGeometry(null, arcPen, arc);
        drawingContext.DrawLine(arcPen, new Point(centerX - radius, baselineY), new Point(centerX + radius, baselineY));

        foreach (int tickAngle in new[] { -90, -60, -30, 0, 30, 60, 90 })
        {
            var point = PointOnArc(tickAngle, centerX, baselineY, radius);
            var outward = point - new Point(centerX, baselineY);
            if (outward.Length > 0)
                outward.Normalize();
            drawingContext.DrawLine(guidePen, point, point + outward * 5);
        }

        int visualAngle = Angle == StackedTextAngle ? 0 : Angle;
        var indicator = PointOnArc(visualAngle, centerX, baselineY, radius);
        drawingContext.DrawLine(indicatorPen, new Point(centerX, baselineY), indicator);
        drawingContext.PushTransform(new RotateTransform(45, indicator.X, indicator.Y));
        drawingContext.DrawRectangle(SystemColors.HighlightBrush, indicatorPen,
            new Rect(indicator.X - 4, indicator.Y - 4, 8, 8));
        drawingContext.Pop();

        string sample = Angle == StackedTextAngle ? "T\nE\nX\nT" : "Text";
        var formatted = new FormattedText(
            sample,
            CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            new Typeface(SystemFonts.MessageFontFamily, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
            12,
            SystemColors.ControlTextBrush,
            VisualTreeHelper.GetDpi(this).PixelsPerDip);
        double textCenterY = baselineY - radius * 0.48;
        drawingContext.PushTransform(new RotateTransform(-visualAngle, centerX, textCenterY));
        drawingContext.DrawText(formatted,
            new Point(centerX - formatted.Width / 2, textCenterY - formatted.Height / 2));
        drawingContext.Pop();

        if (IsKeyboardFocusWithin)
        {
            var focusPen = new Pen(SystemColors.HighlightBrush, 1) { DashStyle = DashStyles.Dot };
            focusPen.Freeze();
            drawingContext.DrawRoundedRectangle(null, focusPen, new Rect(1, 1, width - 2, height - 2), 2, 2);
        }
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        Focus();
        CaptureMouse();
        SetAngleFromPointer(e.GetPosition(this));
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (IsMouseCaptured && e.LeftButton == MouseButtonState.Pressed)
            SetAngleFromPointer(e.GetPosition(this));
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (IsMouseCaptured)
            ReleaseMouseCapture();
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        int step = (Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? 15 : 1;
        int current = Angle == StackedTextAngle ? 0 : Angle;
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
        double radians = angle * Math.PI / 180;
        return new Point(centerX - Math.Sin(radians) * radius, baselineY - Math.Cos(radians) * radius);
    }

    private static object CoerceAngle(DependencyObject dependencyObject, object value)
    {
        int angle = (int)value;
        return angle == StackedTextAngle ? angle : Math.Clamp(angle, MinimumAngle, MaximumAngle);
    }

    private static void OnAngleChanged(DependencyObject dependencyObject, DependencyPropertyChangedEventArgs e)
    {
        var dial = (FormatCellsOrientationDial)dependencyObject;
        dial.AngleChanged?.Invoke(dial, (int)e.NewValue);
    }
}
