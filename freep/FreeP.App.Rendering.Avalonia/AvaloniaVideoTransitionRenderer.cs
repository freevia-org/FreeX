using System.IO;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using FreeP.App.Compositor;
using FreeP.Core.Model;

namespace FreeP.App.Rendering.Avalonia;

public sealed class AvaloniaVideoTransitionRenderer(CancellationToken cancellation) : IPresentationVideoTransitionRenderer
{
    // Called on the same UI thread as SlideRenderer.RenderToBytes.
    public byte[] Render(byte[] outgoing, byte[] incoming, PresentationVideoTransitionFrame frame)
    {
        cancellation.ThrowIfCancellationRequested();
        var progress = double.IsNaN(frame.Progress) ? 0 : Math.Clamp(frame.Progress, 0, 1);
        if (progress <= 0) return outgoing;
        if (progress >= 1) return incoming;
        using var fromStream = new MemoryStream(outgoing);
        using var toStream = new MemoryStream(incoming);
        using var from = new Bitmap(fromStream);
        using var to = new Bitmap(toStream);
        var bounds = new Rect(0, 0, to.PixelSize.Width, to.PixelSize.Height);
        using var bitmap = new RenderTargetBitmap(to.PixelSize);
        using (var context = bitmap.CreateDrawingContext())
        {
            switch (frame.Kind)
            {
                case TransitionKind.Fade:
                    if (frame.FadeThroughBlack)
                    {
                        context.DrawRectangle(Brushes.Black, null, bounds);
                        using (context.PushOpacity(progress < 0.5 ? 1 - 2 * progress : 2 * progress - 1))
                            context.DrawImage(progress < 0.5 ? from : to, bounds);
                        break;
                    }
                    context.DrawImage(from, bounds);
                    using (context.PushOpacity(progress))
                        context.DrawImage(to, bounds);
                    break;
                case TransitionKind.Wipe:
                    var clip = SlideShowMaskGeometryPlanner.BuildRevealTransitionRect(
                        bounds.Width, bounds.Height, progress,
                        frame.Playback.IncomingOffsetX, frame.Playback.IncomingOffsetY);
                    context.DrawImage(from, bounds);
                    using (context.PushClip(new Rect(clip.X, clip.Y, clip.Width, clip.Height)))
                        context.DrawImage(to, bounds);
                    break;
                case TransitionKind.Push:
                case TransitionKind.Fly:
                    var state = SlideShowPushFrameStatePlanner.Build(frame.Playback, progress, bounds.Width, bounds.Height);
                    using (context.PushTransform(Matrix.CreateTranslation(state.OutgoingOffsetX, state.OutgoingOffsetY)))
                        context.DrawImage(from, bounds);
                    using (context.PushTransform(Matrix.CreateTranslation(state.IncomingOffsetX, state.IncomingOffsetY)))
                        context.DrawImage(to, bounds);
                    break;
                default:
                    throw new NotSupportedException($"Unsupported video transition {frame.Kind}.");
            }
        }
        using var output = new MemoryStream();
        bitmap.Save(output);
        return output.ToArray();
    }

    public void Dispose() { }
}
