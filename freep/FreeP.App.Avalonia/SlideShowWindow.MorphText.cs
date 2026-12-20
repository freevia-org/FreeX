using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Free.Shared.Drawing;
using FreeP.App.Compositor;
using FreeP.App.Rendering.Avalonia;
using FreeP.Core.Model;

namespace FreeP.App.Avalonia;

public sealed partial class SlideShowWindow
{
    private sealed record MorphRaster(RenderTargetBitmap Bitmap, Rect StageBounds);
    private readonly List<MorphRaster> _morphRasters = new();
    private readonly List<Image> _morphImages = new();
    private readonly HashSet<uint> _morphSuppressedShapes = new();
    private RenderTargetBitmap? _morphSnapshot;

    private MorphRaster? RenderMorphRaster(Slide slide, SlideShape shape, double width, double height)
    {
        RenderTargetBitmap? bitmap = null;
        try
        {
            var tempSlide = MorphTextGeometry.CreateRasterSlide(slide, shape);
            var transform = SlideTransformCore.Compute(width, height, _slideDipW, _slideDipH);
            var origin = transform.SlideToScreen(SlideTransformCore.EmuToDip(shape.OffsetXEmu),
                SlideTransformCore.EmuToDip(shape.OffsetYEmu));
            double right = origin.X + transform.ScaleDipToScreen(SlideTransformCore.EmuToDip(shape.ExtentCxEmu));
            double bottom = origin.Y + transform.ScaleDipToScreen(SlideTransformCore.EmuToDip(shape.ExtentCyEmu));
            // Text overflow, inherited strokes and effects need not respect authored bounds.
            // Crop only a resolved, unadorned rectangle; otherwise preserve the full stage.
            var ops = SlideCompositor.Compose(_presentation, tempSlide, _presentation.Slides.IndexOf(slide),
                    includeBackground: false, includeTemplateShapes: false)
                .OfType<DrawOp.Shape>().Where(op => op.ShapeId == shape.Id).ToArray();
            bool canCrop = shape.Kind == SlideShapeKind.AutoShape
                && shape.AutoShapeKind == DrawingShapeKind.Rectangle
                && shape.RotationDeg == 0 && shape.TextBody is null
                && ops.Length == 1 && ops[0].Text is null && ops[0].Outline is ResolvedOutline.None
                && ops[0].Effects is null && !ops[0].FlipH && !ops[0].FlipV;
            double x = canCrop ? Math.Max(0, Math.Floor(origin.X - 2)) : 0;
            double y = canCrop ? Math.Max(0, Math.Floor(origin.Y - 2)) : 0;
            right = canCrop ? Math.Min(Math.Ceiling(width), Math.Ceiling(right + 2)) : Math.Ceiling(width);
            bottom = canCrop ? Math.Min(Math.Ceiling(height), Math.Ceiling(bottom + 2)) : Math.Ceiling(height);
            if (right <= x || bottom <= y)
                return null;
            var canvas = new SlideCanvas { Presentation = _presentation, Slide = tempSlide,
                SlideIndex = _presentation.Slides.IndexOf(slide), RenderSlideBackground = false,
                RenderSlideShapesOnly = true, Width = width, Height = height };
            var crop = new Canvas { Width = right - x, Height = bottom - y, ClipToBounds = true };
            Canvas.SetLeft(canvas, -x);
            Canvas.SetTop(canvas, -y);
            crop.Children.Add(canvas);
            crop.Measure(new Size(right - x, bottom - y));
            crop.Arrange(new Rect(0, 0, right - x, bottom - y));
            bitmap = new RenderTargetBitmap(new PixelSize((int)(right - x), (int)(bottom - y)));
            bitmap.Render(crop);
            var raster = new MorphRaster(bitmap, new Rect(x, y, right - x, bottom - y));
            _morphRasters.Add(raster);
            return raster;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException and not AccessViolationException)
        {
            bitmap?.Dispose();
            return null;
        }
    }

    private void ReleaseMorphRasters()
    {
        foreach (var image in _morphImages)
        {
            _animOverlay.Children.Remove(image);
            image.Source = null;
        }
        _morphImages.Clear();
        foreach (var id in _morphSuppressedShapes)
            _slideCanvas.SuppressedShapeIds.Remove(id);
        _morphSuppressedShapes.Clear();
        foreach (var raster in _morphRasters)
            raster.Bitmap.Dispose();
        _morphRasters.Clear();
        if (_morphSnapshot is { } snapshot)
        {
            if (ReferenceEquals(_transitionBackImage.Source, snapshot))
                _transitionBackImage.Source = null;
            snapshot.Dispose();
            _morphSnapshot = null;
        }
    }
    private MorphTextMeasure CreateMorphMeasure(Slide? source, Slide target)
    {
        var from = source is null ? null : FreeP.App.Rendering.Avalonia.SlideCanvas.CreateMorphTextMeasure(_presentation, source);
        var to = FreeP.App.Rendering.Avalonia.SlideCanvas.CreateMorphTextMeasure(_presentation, target);
        return new MorphTextMeasure((shape, start, length) => source is not null && source.Shapes.Contains(shape)
            ? from!.Measure(shape, start, length) : to.Measure(shape, start, length), () =>
            {
                from?.Dispose();
                to.Dispose();
            });
    }

    private static void ClipMorphToken(Image image, SlideShowMorphOverlayRendererPlan overlay, Rect bounds)
    {
        if (overlay.Kind == SlideShowMorphOverlayKind.TextToken)
            image.Clip = new RectangleGeometry(new Rect(overlay.TargetBounds.X - bounds.X, overlay.TargetBounds.Y - bounds.Y,
                overlay.TargetBounds.Width, overlay.TargetBounds.Height));
    }
}
