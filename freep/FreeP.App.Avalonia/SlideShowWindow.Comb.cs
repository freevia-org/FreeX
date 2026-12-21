using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using FreeP.App.Compositor;
using FreeP.Core.Model;

namespace FreeP.App.Avalonia;

public sealed partial class SlideShowWindow
{
    private Canvas? _combOverlay;
    private RenderTargetBitmap? _combOutgoing;
    private RenderTargetBitmap? _combIncoming;
    private DispatcherTimer? _combTimer;

    private void ClearCombTransition()
    {
        if (_combTimer is not null)
        {
            _combTimer.Stop();
            _activeTimers.Remove(_combTimer);
            _combTimer = null;
        }
        if (_combOverlay is not null)
        {
            _animOverlay.Children.Remove(_combOverlay);
            _combOverlay = null;
        }
        _combOutgoing?.Dispose();
        _combIncoming?.Dispose();
        _combOutgoing = _combIncoming = null;
    }

    private void PlayCombTransition(Slide slide, SlideShowTransitionPlaybackPlan playback)
    {
        ClearCombTransition();
        var plan = SlideShowCombTransitionPlan.FromPlayback(playback);
        _combOutgoing = CaptureCurrentSlide();
        _slideCanvas.Slide = slide;
        _slideCanvas.Clip = null;
        _slideCanvas.RenderTransform = null;
        _slideCanvas.Opacity = 1;
        _slideCanvas.Refresh();
        _combIncoming = CaptureCurrentSlide();
        if (_combOutgoing is null || _combIncoming is null)
        {
            ClearCombTransition();
            return;
        }

        var w = _slideCanvas.Bounds.Width;
        var h = _slideCanvas.Bounds.Height;
        _animOverlay.Width = w;
        _animOverlay.Height = h;
        var overlay = new Canvas { Width = w, Height = h, IsHitTestVisible = false, ClipToBounds = true };
        _combOverlay = overlay;
        _animOverlay.Children.Add(overlay);
        var initial = SlideShowCombTransitionPlanner.BuildBands(w, h, 0, plan);
        var images = new (Image Outgoing, Image Incoming)[initial.Count];
        for (var i = 0; i < initial.Count; i++)
        {
            var r = initial[i].Bounds;
            var layer = new Canvas { Width = r.Width, Height = r.Height, ClipToBounds = true };
            Canvas.SetLeft(layer, r.X);
            Canvas.SetTop(layer, r.Y);
            overlay.Children.Add(layer);
            images[i] = (AddImage(_combOutgoing), AddImage(_combIncoming));

            Image AddImage(IImage source)
            {
                var image = new Image { Source = source, Width = w, Height = h, Stretch = Stretch.Fill };
                layer.Children.Add(image);
                return image;
            }
        }

        void Render(double progress)
        {
            var bands = SlideShowCombTransitionPlanner.BuildBands(w, h, progress, plan);
            for (var i = 0; i < bands.Count; i++)
            {
                var band = bands[i];
                Canvas.SetLeft(images[i].Outgoing, -band.Bounds.X + band.OutgoingX);
                Canvas.SetTop(images[i].Outgoing, -band.Bounds.Y + band.OutgoingY);
                Canvas.SetLeft(images[i].Incoming, -band.Bounds.X + band.IncomingX);
                Canvas.SetTop(images[i].Incoming, -band.Bounds.Y + band.IncomingY);
            }
        }

        Render(0);
        var clock = Stopwatch.StartNew();
        var timer = TrackTimer(new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(16) });
        _combTimer = timer;
        timer.Tick += (_, _) =>
        {
            var progress = Math.Min(1, clock.Elapsed.TotalMilliseconds / Math.Max(1, playback.DurationMs));
            if (progress >= 1) ClearCombTransition();
            else Render(progress);
        };
        timer.Start();
    }
}
