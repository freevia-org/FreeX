using System.IO;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using FreeP.App.Compositor;
using FreeP.Core.Model;

namespace FreeP.App.Rendering.Avalonia;

public sealed class AvaloniaVideoTransitionRenderer(CancellationToken cancellation) : IPresentationVideoTransitionRenderer, IPresentationVideoShapeAnimationRenderer
{
    public byte[] RenderSlide(Presentation presentation, int slideIndex, int width, int height,
        IReadOnlyList<PresentationVideoShapeAnimationState> states)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellation.ThrowIfCancellationRequested();
        PresentationVideoCharacterClips.Validate(presentation, slideIndex, states,
            () => SlideCanvas.CreateCharacterRangeMeasure(presentation, presentation.Slides[slideIndex]));
        var bytes = SlideRenderer.RenderAnimatedToBytes(presentation, slideIndex, width, height, states);
        cancellation.ThrowIfCancellationRequested();
        return bytes;
    }

    private byte[]? _outgoingBytes;
    private byte[]? _incomingBytes;
    private Bitmap? _outgoingImage;
    private Bitmap? _incomingImage;
    private bool _disposed;

    // Called on the same UI thread as SlideRenderer.RenderToBytes.
    public byte[] Render(byte[] outgoing, byte[] incoming, PresentationVideoTransitionFrame frame)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellation.ThrowIfCancellationRequested();
        var progress = double.IsNaN(frame.Progress) ? 0 : Math.Clamp(frame.Progress, 0, 1);
        // Pan and Gallery already overlap the incoming surface at the slideshow's start.
        if (progress <= 0 && frame.Kind is not (TransitionKind.Pan or TransitionKind.Gallery)) return outgoing;
        if (progress >= 1) return incoming;
        EnsureImages(outgoing, incoming);
        var from = _outgoingImage!;
        var to = _incomingImage!;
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
                case TransitionKind.Zoom:
                    var zoom = (frame.ZoomPlan ?? throw new InvalidDataException("Missing Zoom plan."))
                        .Sample(progress, bounds.Width, bounds.Height);
                    context.DrawImage(from, bounds);
                    context.DrawImage(to, new Rect(zoom.X, zoom.Y, zoom.Width, zoom.Height));
                    break;
                case TransitionKind.Pan:
                    var pan = (frame.PanPlan ?? throw new InvalidDataException("Missing Pan plan."))
                        .Sample(progress, bounds.Width, bounds.Height);
                    context.DrawImage(from, bounds);
                    context.DrawImage(to, new Rect(pan.X, pan.Y, pan.Width, pan.Height));
                    break;
                case TransitionKind.Gallery:
                    var gallery = (frame.GalleryPlan ?? throw new InvalidDataException("Missing Gallery plan."))
                        .Sample(progress, bounds.Width, bounds.Height);
                    context.DrawRectangle(Brushes.Black, null, bounds);
                    var galleryFrom = gallery.Outgoing;
                    var galleryTo = gallery.Incoming;
                    context.DrawImage(from, new Rect(galleryFrom.X, galleryFrom.Y, galleryFrom.Width, galleryFrom.Height));
                    context.DrawImage(to, new Rect(galleryTo.X, galleryTo.Y, galleryTo.Width, galleryTo.Height));
                    break;
                case TransitionKind.Push:
                case TransitionKind.Fly:
                    var state = SlideShowPushFrameStatePlanner.Build(frame.Playback, progress, bounds.Width, bounds.Height);
                    using (context.PushTransform(Matrix.CreateTranslation(state.OutgoingOffsetX, state.OutgoingOffsetY)))
                        context.DrawImage(from, bounds);
                    using (context.PushTransform(Matrix.CreateTranslation(state.IncomingOffsetX, state.IncomingOffsetY)))
                        context.DrawImage(to, bounds);
                    break;
                case TransitionKind.Cover:
                case TransitionKind.Uncover:
                case TransitionKind.Split:
                    var directional = (frame.CoverUncoverSplitPlan
                        ?? throw new InvalidDataException("Missing Cover/Uncover/Split plan."))
                        .Sample(progress, bounds.Width, bounds.Height);
                    if (frame.Kind == TransitionKind.Cover)
                    {
                        context.DrawImage(from, bounds);
                        using (context.PushTransform(Matrix.CreateTranslation(directional.IncomingX, directional.IncomingY)))
                            context.DrawImage(to, bounds);
                        break;
                    }
                    var mask = new GeometryGroup();
                    foreach (var rect in directional.Clips)
                        mask.Children.Add(new RectangleGeometry(new Rect(rect.X, rect.Y, rect.Width, rect.Height)));
                    context.DrawImage(directional.ClipOutgoing ? to : from, bounds);
                    using (context.PushGeometryClip(mask))
                        context.DrawImage(directional.ClipOutgoing ? from : to, bounds);
                    break;
                case TransitionKind.Wheel:
                case TransitionKind.WheelReverse:
                    var wheel = (frame.WheelPlan ?? throw new InvalidDataException("Missing Wheel plan."))
                        .Sample(progress, bounds.Width, bounds.Height);
                    context.DrawImage(from, bounds);
                    if (wheel.IsFullyOpen)
                        context.DrawImage(to, bounds);
                    else if (!wheel.IsCollapsed)
                    {
                        var wheelMask = new GeometryGroup { FillRule = FillRule.NonZero };
                        foreach (var arc in wheel.Arcs)
                        {
                            var figure = new PathFigure { StartPoint = new Point(arc.Center.X, arc.Center.Y), IsClosed = true, IsFilled = true };
                            figure.Segments ??= [];
                            figure.Segments.Add(new LineSegment { Point = new Point(arc.Start.X, arc.Start.Y) });
                            figure.Segments.Add(new ArcSegment
                            {
                                Point = new Point(arc.End.X, arc.End.Y), Size = new Size(arc.Radius, arc.Radius),
                                RotationAngle = 0, IsLargeArc = arc.IsLargeArc,
                                SweepDirection = arc.IsClockwise ? SweepDirection.Clockwise : SweepDirection.CounterClockwise
                            });
                            var path = new PathGeometry();
                            path.Figures ??= [];
                            path.Figures.Add(figure);
                            wheelMask.Children.Add(path);
                        }
                        using (context.PushGeometryClip(wheelMask))
                            context.DrawImage(to, bounds);
                    }
                    break;
                case TransitionKind.Dissolve:
                case TransitionKind.Blinds:
                case TransitionKind.RandomBar:
                    var blinds = frame.Kind == TransitionKind.Dissolve
                        ? (frame.DissolvePlan ?? throw new InvalidDataException("Missing Dissolve plan."))
                            .Sample(progress, bounds.Width, bounds.Height)
                        : frame.Kind == TransitionKind.RandomBar
                        ? (frame.RandomBarPlan ?? throw new InvalidDataException("Missing RandomBar plan."))
                            .Sample(progress, bounds.Width, bounds.Height)
                        : (frame.BlindsPlan ?? throw new InvalidDataException("Missing Blinds plan."))
                            .Sample(progress, bounds.Width, bounds.Height);
                    var blindMask = new GeometryGroup { FillRule = FillRule.NonZero };
                    foreach (var rect in blinds)
                        if (rect.Width > 0 && rect.Height > 0)
                            blindMask.Children.Add(new RectangleGeometry(new Rect(rect.X, rect.Y, rect.Width, rect.Height)));
                    context.DrawImage(from, bounds);
                    using (context.PushGeometryClip(blindMask))
                        context.DrawImage(to, bounds);
                    break;
                case TransitionKind.Comb:
                    var bands = SlideShowCombTransitionPlanner.BuildBands(bounds.Width, bounds.Height, progress,
                        frame.CombPlan ?? throw new InvalidDataException("Missing Comb plan."));
                    context.DrawImage(from, bounds);
                    foreach (var band in bands)
                    {
                        var rect = band.Bounds;
                        using (context.PushClip(new Rect(rect.X, rect.Y, rect.Width, rect.Height)))
                        {
                            using (context.PushTransform(Matrix.CreateTranslation(band.OutgoingX, band.OutgoingY)))
                                context.DrawImage(from, bounds);
                            using (context.PushTransform(Matrix.CreateTranslation(band.IncomingX, band.IncomingY)))
                                context.DrawImage(to, bounds);
                        }
                    }
                    break;
                case TransitionKind.Strips:
                    var strips = SlideShowStripsTransitionFrameStatePlanner.Build(
                        frame.StripsPlan ?? throw new InvalidDataException("Missing Strips plan."),
                        progress, bounds.Width, bounds.Height);
                    context.DrawImage(from, bounds);
                    if (strips.IsFullyOpen)
                    {
                        context.DrawImage(to, bounds);
                        break;
                    }
                    var stripGeometry = new GeometryGroup { FillRule = FillRule.NonZero };
                    foreach (var polygon in strips.IncomingPolygons)
                    {
                        if (polygon.Points.Count < 3) continue;
                        var figure = new PathFigure
                        {
                            StartPoint = new Point(polygon.Points[0].X, polygon.Points[0].Y),
                            IsClosed = true, IsFilled = true
                        };
                        figure.Segments ??= [];
                        foreach (var point in polygon.Points.Skip(1))
                            figure.Segments.Add(new LineSegment { Point = new Point(point.X, point.Y) });
                        var path = new PathGeometry();
                        path.Figures ??= [];
                        path.Figures.Add(figure);
                        stripGeometry.Children.Add(path);
                    }
                    using (context.PushGeometryClip(stripGeometry))
                        context.DrawImage(to, bounds);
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
                    var geometry = new GeometryGroup { FillRule = FillRule.NonZero };
                    foreach (var polygon in outgoingMask
                        ? frame.SampleOutgoingPage(to.PixelSize.Width, to.PixelSize.Height)
                        : frame.Kind is TransitionKind.Wind or TransitionKind.Warp or TransitionKind.Vortex
                            ? frame.SampleIncomingSweptMask(to.PixelSize.Width, to.PixelSize.Height)
                            : frame.SampleIncomingPolygonClip(to.PixelSize.Width, to.PixelSize.Height))
                    {
                        if (polygon.Points.Count < 3) continue;
                        var figure = new PathFigure
                        {
                            StartPoint = new Point(polygon.Points[0].X, polygon.Points[0].Y),
                            IsClosed = true, IsFilled = true
                        };
                        figure.Segments ??= [];
                        foreach (var point in polygon.Points.Skip(1))
                            figure.Segments.Add(new LineSegment { Point = new Point(point.X, point.Y) });
                        var path = new PathGeometry();
                        path.Figures ??= [];
                        path.Figures.Add(figure);
                        geometry.Children.Add(path);
                    }
                    context.DrawImage(outgoingMask ? to : from, bounds);
                    using (context.PushGeometryClip(geometry))
                        context.DrawImage(outgoingMask ? from : to, bounds);
                    break;
                default:
                    throw new NotSupportedException($"Unsupported video transition {frame.Kind}.");
            }
        }
        using var output = new MemoryStream();
        bitmap.Save(output);
        cancellation.ThrowIfCancellationRequested();
        return output.ToArray();
    }

    private void EnsureImages(byte[] outgoing, byte[] incoming)
    {
        if (ReferenceEquals(_outgoingBytes, outgoing) && ReferenceEquals(_incomingBytes, incoming))
            return;

        using var fromStream = new MemoryStream(outgoing);
        using var toStream = new MemoryStream(incoming);
        var from = new Bitmap(fromStream);
        Bitmap to;
        try { to = new Bitmap(toStream); }
        catch
        {
            from.Dispose();
            throw;
        }

        ReleaseImages();
        _outgoingImage = from;
        _incomingImage = to;
        _outgoingBytes = outgoing;
        _incomingBytes = incoming;
    }

    private void ReleaseImages()
    {
        _outgoingImage?.Dispose();
        _incomingImage?.Dispose();
        _outgoingImage = _incomingImage = null;
        _outgoingBytes = _incomingBytes = null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        ReleaseImages();
    }
}
