using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using FreeP.App.Compositor;
using FreeP.Core.Model;

namespace FreeP.App.Host;

public sealed partial class SlideShowWindow
{
    private Canvas? _combOverlay;

    private void ClearCombTransition()
    {
        if (_combOverlay is null) return;
        _animOverlay.Children.Remove(_combOverlay);
        _combOverlay = null;
    }

    private void PlayCombTransition(Slide slide, SlideShowTransitionPlaybackPlan playback)
    {
        ClearCombTransition();
        var plan = SlideShowCombTransitionPlan.FromPlayback(playback);
        var outgoing = CaptureCurrentSlide();
        _slideCanvas.Slide = slide;
        _slideCanvas.Clip = null;
        _slideCanvas.RenderTransform = Transform.Identity;
        _slideCanvas.Opacity = 1;
        _slideCanvas.Refresh();
        var incoming = CaptureCurrentSlide();
        if (outgoing is null || incoming is null) return;

        var w = _slideCanvas.ActualWidth;
        var h = _slideCanvas.ActualHeight;
        _animOverlay.Width = w;
        _animOverlay.Height = h;
        var overlay = new Canvas { Width = w, Height = h, IsHitTestVisible = false, ClipToBounds = true };
        _combOverlay = overlay;
        _animOverlay.Children.Add(overlay);
        var storyboard = new Storyboard();
        var duration = TimeSpan.FromMilliseconds(playback.DurationMs);
        var initial = SlideShowCombTransitionPlanner.BuildBands(w, h, 0, plan);
        const int steps = 30;
        var frames = Enumerable.Range(0, steps + 1)
            .Select(step => SlideShowCombTransitionPlanner.BuildBands(w, h, step / (double)steps, plan))
            .ToArray();
        for (var i = 0; i < initial.Count; i++)
        {
            var band = initial[i];
            var r = band.Bounds;
            var layer = new Canvas { Width = r.Width, Height = r.Height, ClipToBounds = true };
            Canvas.SetLeft(layer, r.X);
            Canvas.SetTop(layer, r.Y);
            overlay.Children.Add(layer);
            AddImage(outgoing, false);
            AddImage(incoming, true);

            void AddImage(ImageSource source, bool isIncoming)
            {
                var transform = new TranslateTransform();
                var image = new Image { Source = source, Width = w, Height = h, Stretch = Stretch.Fill, RenderTransform = transform };
                Canvas.SetLeft(image, -r.X);
                Canvas.SetTop(image, -r.Y);
                layer.Children.Add(image);
                var animation = new DoubleAnimationUsingKeyFrames { Duration = new Duration(duration), FillBehavior = FillBehavior.Stop };
                for (var step = 0; step <= steps; step++)
                {
                    var state = frames[step][i];
                    var offset = plan.HorizontalAxis
                        ? (isIncoming ? state.IncomingX : state.OutgoingX)
                        : (isIncoming ? state.IncomingY : state.OutgoingY);
                    animation.KeyFrames.Add(new LinearDoubleKeyFrame(offset, KeyTime.FromTimeSpan(TimeSpan.FromTicks(duration.Ticks * step / steps))));
                }
                Storyboard.SetTarget(animation, transform);
                Storyboard.SetTargetProperty(animation, new PropertyPath(plan.HorizontalAxis ? TranslateTransform.XProperty : TranslateTransform.YProperty));
                storyboard.Children.Add(animation);
            }
        }
        storyboard.Completed += (_, _) => { if (ReferenceEquals(_combOverlay, overlay)) ClearCombTransition(); };
        _pendingStoryboards.Add(storyboard);
        storyboard.Begin(this, true);
    }
}
