using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace FreeX.App.Avalonia;

/// <summary>Draws the animated copy/cut border without rebuilding the worksheet grid.</summary>
internal sealed class ClipboardMarqueeVisual(double thickness) : Control
{
    private DispatcherTimer? _timer;
    private int _phase;

    internal int Phase => _phase;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(80) };
        _timer.Tick += OnTick;
        _timer.Start();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (_timer is not null)
        {
            _timer.Stop();
            _timer.Tick -= OnTick;
            _timer = null;
        }
        base.OnDetachedFromVisualTree(e);
    }

    internal void AdvancePhase()
    {
        _phase = (_phase + 3) % 16;
        InvalidateVisual();
    }

    private void OnTick(object? sender, EventArgs e) => AdvancePhase();

    public override void Render(DrawingContext context)
    {
        var rect = new Rect(Bounds.Size).Deflate(thickness / 2);
        if (rect.Width <= 0 || rect.Height <= 0) return;
        var offset = _phase / 2.0;
        var black = new Pen(Brushes.Black, thickness * 5 / 3, new DashStyle([4, 4], offset));
        var white = new Pen(Brushes.White, thickness, new DashStyle([4, 4], offset));
        context.DrawRectangle(null, black, rect);
        context.DrawRectangle(null, white, rect);
    }
}
