using System.IO;
using System.Collections.Concurrent;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using FreeP.App.Compositor;
using FreeP.App.Rendering.Wpf;
using FreeP.Core.Model;

namespace FreeP.App.Host;

internal sealed class WpfVideoTransitionRenderer : IPresentationVideoTransitionRenderer, IPresentationVideoShapeAnimationRenderer
{
    public byte[] RenderSlide(Presentation presentation, int slideIndex, int width, int height,
        IReadOnlyList<PresentationVideoShapeAnimationState> states)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _cancellation.ThrowIfCancellationRequested();
        var result = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        _queue.Add(() =>
        {
            try
            {
                _cancellation.ThrowIfCancellationRequested();
                PresentationVideoCharacterClips.Validate(presentation, slideIndex, states,
                    () => SlideCanvas.CreateCharacterRangeMeasure(presentation, presentation.Slides[slideIndex]));
                result.SetResult(WpfPresentationSlideImageRenderer.RenderOnSta(
                    presentation, slideIndex, width, height, false, states));
            }
            catch (Exception ex) { result.SetException(ex); }
        });
        var bytes = result.Task.GetAwaiter().GetResult();
        _cancellation.ThrowIfCancellationRequested();
        return bytes;
    }

    private readonly BlockingCollection<Action> _queue = new();
    private readonly Thread _thread;
    private readonly CancellationToken _cancellation;
    private bool _disposed;
    private byte[]? _outgoingBytes;
    private byte[]? _incomingBytes;
    private BitmapImage? _outgoingImage;
    private BitmapImage? _incomingImage;

    public WpfVideoTransitionRenderer(CancellationToken cancellation)
    {
        _cancellation = cancellation;
        _thread = new Thread(() =>
        {
            try
            {
                foreach (var work in _queue.GetConsumingEnumerable())
                    work();
            }
            finally
            {
                _outgoingImage = _incomingImage = null;
                _outgoingBytes = _incomingBytes = null;
                Dispatcher.CurrentDispatcher.InvokeShutdown();
            }
        }) { IsBackground = true, Name = "FreeP video renderer" };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
    }

    public byte[] Render(byte[] outgoing, byte[] incoming, PresentationVideoTransitionFrame frame)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _cancellation.ThrowIfCancellationRequested();
        var progress = double.IsNaN(frame.Progress) ? 0 : Math.Clamp(frame.Progress, 0, 1);
        // Pan and Gallery already overlap the incoming surface at the slideshow's start.
        if (progress <= 0 && frame.Kind is not (TransitionKind.Pan or TransitionKind.Gallery)) return outgoing;
        if (progress >= 1) return incoming;
        var result = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        _queue.Add(() =>
        {
            try
            {
                _cancellation.ThrowIfCancellationRequested();
                result.SetResult(RenderOnSta(outgoing, incoming, frame with { Progress = progress }));
            }
            catch (Exception ex) { result.SetException(ex); }
        });
        var bytes = result.Task.GetAwaiter().GetResult();
        _cancellation.ThrowIfCancellationRequested();
        return bytes;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _queue.CompleteAdding();
        _thread.Join();
        _queue.Dispose();
    }

    private byte[] RenderOnSta(byte[] outgoing, byte[] incoming, PresentationVideoTransitionFrame frame)
    {
        static BitmapImage Decode(byte[] bytes)
        {
            using var stream = new MemoryStream(bytes);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = stream;
            image.EndInit();
            return image;
        }

        // All bitmap access stays on the renderer's STA; retain only the current pair.
        if (!ReferenceEquals(_outgoingBytes, outgoing) || !ReferenceEquals(_incomingBytes, incoming))
        {
            var decodedFrom = Decode(outgoing);
            var decodedTo = Decode(incoming);
            _outgoingImage = decodedFrom;
            _incomingImage = decodedTo;
            _outgoingBytes = outgoing;
            _incomingBytes = incoming;
        }
        var from = _outgoingImage!;
        var to = _incomingImage!;
        var bounds = new Rect(0, 0, to.PixelWidth, to.PixelHeight);
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            switch (frame.Kind)
            {
                case TransitionKind.Fade:
                    if (frame.FadeThroughBlack)
                    {
                        context.DrawRectangle(Brushes.Black, null, bounds);
                        context.PushOpacity(frame.Progress < 0.5 ? 1 - 2 * frame.Progress : 2 * frame.Progress - 1);
                        context.DrawImage(frame.Progress < 0.5 ? from : to, bounds);
                        context.Pop();
                        break;
                    }
                    context.DrawImage(from, bounds);
                    context.PushOpacity(frame.Progress);
                    context.DrawImage(to, bounds);
                    context.Pop();
                    break;
                case TransitionKind.Wipe:
                    var clip = SlideShowMaskGeometryPlanner.BuildRevealTransitionRect(
                        bounds.Width, bounds.Height, frame.Progress,
                        frame.Playback.IncomingOffsetX, frame.Playback.IncomingOffsetY);
                    context.DrawImage(from, bounds);
                    context.PushClip(new RectangleGeometry(new Rect(clip.X, clip.Y, clip.Width, clip.Height)));
                    context.DrawImage(to, bounds);
                    context.Pop();
                    break;
                case TransitionKind.Zoom:
                    var zoom = (frame.ZoomPlan ?? throw new InvalidDataException("Missing Zoom plan."))
                        .Sample(frame.Progress, bounds.Width, bounds.Height);
                    context.DrawImage(from, bounds);
                    context.DrawImage(to, new Rect(zoom.X, zoom.Y, zoom.Width, zoom.Height));
                    break;
                case TransitionKind.Pan:
                    var pan = (frame.PanPlan ?? throw new InvalidDataException("Missing Pan plan."))
                        .Sample(frame.Progress, bounds.Width, bounds.Height);
                    context.DrawImage(from, bounds);
                    context.DrawImage(to, new Rect(pan.X, pan.Y, pan.Width, pan.Height));
                    break;
                case TransitionKind.Gallery:
                    var gallery = (frame.GalleryPlan ?? throw new InvalidDataException("Missing Gallery plan."))
                        .Sample(frame.Progress, bounds.Width, bounds.Height);
                    context.DrawRectangle(Brushes.Black, null, bounds);
                    var galleryFrom = gallery.Outgoing;
                    var galleryTo = gallery.Incoming;
                    context.DrawImage(from, new Rect(galleryFrom.X, galleryFrom.Y, galleryFrom.Width, galleryFrom.Height));
                    context.DrawImage(to, new Rect(galleryTo.X, galleryTo.Y, galleryTo.Width, galleryTo.Height));
                    break;
                case TransitionKind.Push:
                case TransitionKind.Fly:
                    var state = SlideShowPushFrameStatePlanner.Build(frame.Playback, frame.Progress, bounds.Width, bounds.Height);
                    context.PushTransform(new TranslateTransform(state.OutgoingOffsetX, state.OutgoingOffsetY));
                    context.DrawImage(from, bounds);
                    context.Pop();
                    context.PushTransform(new TranslateTransform(state.IncomingOffsetX, state.IncomingOffsetY));
                    context.DrawImage(to, bounds);
                    context.Pop();
                    break;
                case TransitionKind.Cover:
                case TransitionKind.Uncover:
                case TransitionKind.Split:
                    var directional = (frame.CoverUncoverSplitPlan
                        ?? throw new InvalidDataException("Missing Cover/Uncover/Split plan."))
                        .Sample(frame.Progress, bounds.Width, bounds.Height);
                    if (frame.Kind == TransitionKind.Cover)
                    {
                        context.DrawImage(from, bounds);
                        context.PushTransform(new TranslateTransform(directional.IncomingX, directional.IncomingY));
                        context.DrawImage(to, bounds);
                        context.Pop();
                        break;
                    }
                    var mask = new GeometryGroup { FillRule = FillRule.Nonzero };
                    foreach (var rect in directional.Clips)
                        mask.Children.Add(new RectangleGeometry(new Rect(rect.X, rect.Y, rect.Width, rect.Height)));
                    context.DrawImage(directional.ClipOutgoing ? to : from, bounds);
                    context.PushClip(mask);
                    context.DrawImage(directional.ClipOutgoing ? from : to, bounds);
                    context.Pop();
                    break;
                case TransitionKind.Wheel:
                case TransitionKind.WheelReverse:
                    var wheel = (frame.WheelPlan ?? throw new InvalidDataException("Missing Wheel plan."))
                        .Sample(frame.Progress, bounds.Width, bounds.Height);
                    context.DrawImage(from, bounds);
                    if (wheel.IsFullyOpen)
                        context.DrawImage(to, bounds);
                    else if (!wheel.IsCollapsed)
                    {
                        var wheelMask = new GeometryGroup { FillRule = FillRule.Nonzero };
                        foreach (var arc in wheel.Arcs)
                        {
                            var figure = new PathFigure { StartPoint = new Point(arc.Center.X, arc.Center.Y), IsClosed = true, IsFilled = true };
                            figure.Segments.Add(new LineSegment(new Point(arc.Start.X, arc.Start.Y), true));
                            figure.Segments.Add(new ArcSegment(new Point(arc.End.X, arc.End.Y), new Size(arc.Radius, arc.Radius),
                                0, arc.IsLargeArc, arc.IsClockwise ? SweepDirection.Clockwise : SweepDirection.Counterclockwise, true));
                            var path = new PathGeometry();
                            path.Figures.Add(figure);
                            wheelMask.Children.Add(path);
                        }
                        context.PushClip(wheelMask);
                        context.DrawImage(to, bounds);
                        context.Pop();
                    }
                    break;
                case TransitionKind.Dissolve:
                case TransitionKind.Blinds:
                case TransitionKind.RandomBar:
                    var blinds = frame.Kind == TransitionKind.Dissolve
                        ? (frame.DissolvePlan ?? throw new InvalidDataException("Missing Dissolve plan."))
                            .Sample(frame.Progress, bounds.Width, bounds.Height)
                        : frame.Kind == TransitionKind.RandomBar
                        ? (frame.RandomBarPlan ?? throw new InvalidDataException("Missing RandomBar plan."))
                            .Sample(frame.Progress, bounds.Width, bounds.Height)
                        : (frame.BlindsPlan ?? throw new InvalidDataException("Missing Blinds plan."))
                            .Sample(frame.Progress, bounds.Width, bounds.Height);
                    var blindMask = new GeometryGroup { FillRule = FillRule.Nonzero };
                    foreach (var rect in blinds)
                        if (rect.Width > 0 && rect.Height > 0)
                            blindMask.Children.Add(new RectangleGeometry(new Rect(rect.X, rect.Y, rect.Width, rect.Height)));
                    context.DrawImage(from, bounds);
                    context.PushClip(blindMask);
                    context.DrawImage(to, bounds);
                    context.Pop();
                    break;
                case TransitionKind.Comb:
                    var bands = SlideShowCombTransitionPlanner.BuildBands(bounds.Width, bounds.Height, frame.Progress,
                        frame.CombPlan ?? throw new InvalidDataException("Missing Comb plan."));
                    context.DrawImage(from, bounds);
                    foreach (var band in bands)
                    {
                        var rect = band.Bounds;
                        context.PushClip(new RectangleGeometry(new Rect(rect.X, rect.Y, rect.Width, rect.Height)));
                        context.PushTransform(new TranslateTransform(band.OutgoingX, band.OutgoingY));
                        context.DrawImage(from, bounds);
                        context.Pop();
                        context.PushTransform(new TranslateTransform(band.IncomingX, band.IncomingY));
                        context.DrawImage(to, bounds);
                        context.Pop();
                        context.Pop();
                    }
                    break;
                case TransitionKind.Strips:
                    var strips = SlideShowStripsTransitionFrameStatePlanner.Build(
                        frame.StripsPlan ?? throw new InvalidDataException("Missing Strips plan."),
                        frame.Progress, bounds.Width, bounds.Height);
                    context.DrawImage(from, bounds);
                    if (strips.IsFullyOpen)
                    {
                        context.DrawImage(to, bounds);
                        break;
                    }
                    var stripGeometry = new GeometryGroup { FillRule = FillRule.Nonzero };
                    foreach (var polygon in strips.IncomingPolygons)
                    {
                        if (polygon.Points.Count < 3) continue;
                        var figure = new PathFigure
                        {
                            StartPoint = new Point(polygon.Points[0].X, polygon.Points[0].Y),
                            IsClosed = true, IsFilled = true
                        };
                        foreach (var point in polygon.Points.Skip(1))
                            figure.Segments.Add(new LineSegment(new Point(point.X, point.Y), true));
                        stripGeometry.Children.Add(new PathGeometry([figure]));
                    }
                    context.PushClip(stripGeometry);
                    context.DrawImage(to, bounds);
                    context.Pop();
                    break;
                case TransitionKind.PageCurlSingle:
                case TransitionKind.PageCurlDouble:
                case TransitionKind.Wind:
                case TransitionKind.Warp:
                case TransitionKind.Vortex:
                case TransitionKind.Honeycomb:
                case TransitionKind.Glitter:
                case TransitionKind.Ripple:
                case TransitionKind.Curtains:
                case TransitionKind.Shred:
                case TransitionKind.Drape:
                case TransitionKind.Fracture:
                case TransitionKind.Crush:
                case TransitionKind.Prism:
                case TransitionKind.Prestige:
                    bool outgoingMask = frame.Kind is TransitionKind.PageCurlSingle or TransitionKind.PageCurlDouble;
                    var geometry = new GeometryGroup { FillRule = FillRule.Nonzero };
                    foreach (var polygon in outgoingMask
                        ? frame.SampleOutgoingPage(to.PixelWidth, to.PixelHeight)
                        : frame.Kind is TransitionKind.Wind or TransitionKind.Warp or TransitionKind.Vortex
                            ? frame.SampleIncomingSweptMask(to.PixelWidth, to.PixelHeight)
                            : frame.SampleIncomingPolygonClip(to.PixelWidth, to.PixelHeight))
                    {
                        if (polygon.Points.Count < 3) continue;
                        var figure = new PathFigure
                        {
                            StartPoint = new Point(polygon.Points[0].X, polygon.Points[0].Y),
                            IsClosed = true, IsFilled = true
                        };
                        foreach (var point in polygon.Points.Skip(1))
                            figure.Segments.Add(new LineSegment(new Point(point.X, point.Y), true));
                        geometry.Children.Add(new PathGeometry([figure]));
                    }
                    context.DrawImage(outgoingMask ? to : from, bounds);
                    context.PushClip(geometry);
                    context.DrawImage(outgoingMask ? from : to, bounds);
                    context.Pop();
                    break;
                default:
                    throw new NotSupportedException($"Unsupported video transition {frame.Kind}.");
            }
        }
        var bitmap = new RenderTargetBitmap(to.PixelWidth, to.PixelHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var output = new MemoryStream();
        encoder.Save(output);
        return output.ToArray();
    }
}
