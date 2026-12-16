using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FreeX.App.Presentation.Drawing;
using FreeX.App.Presentation.Drawing.Metafile;
using FreeX.Core.Model;

namespace FreeX.App.UI;

public partial class GridView
{
    private Rect TryGetOleObjectRect(OleObjectModel ole)
    {
        if (!ole.IsVisible || Viewport is null || !OleObjectPreviewPlanner.TryCreateAnchorRange(ole, out var anchor) || anchor is null)
            return Rect.Empty;
        var metrics = GetRenderMetricLookups(Viewport);
        return TryCreateDrawingAnchorRect(metrics, anchor, out var rect)
            ? rect : Rect.Empty;
    }

    // Embedded/linked OLE objects: like Excel when it cannot activate the object, draw each one's
    // cached preview picture (EMF or raster) stretched to its anchor rectangle.

    private static readonly Brush OlePlaceholderFillBrush = MakeBrush(255, 255, 255);
    private static readonly Brush OlePlaceholderTextBrush = MakeBrush(64, 64, 64);
    private static readonly Pen OlePlaceholderPen = CreateFrozenPen(MakeBrush(128, 128, 128), 1);

    private void RenderOleObjects(DrawingContext dc)
    {
        if (OleObjects is not { Count: > 0 } || Viewport == null)
            return;

        var visibleRight = GetDrawingViewportRight();
        var visibleBottom = GetDrawingViewportBottom();
        var pixelsPerDip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var (lastRenderableRow, lastRenderableColumn) = GetRenderableDrawingAnchorBounds(visibleRight, visibleBottom);
        var metricLookups = GetRenderMetricLookups(Viewport);

        foreach (var oleObject in OleObjects)
        {
            if (!oleObject.IsVisible)
                continue;
            if (!OleObjectPreviewPlanner.TryCreateAnchorRange(oleObject, out var anchorRange) ||
                anchorRange is not { } anchor)
                continue;
            if (!CanAnchoredObjectReachDrawingViewport(anchor, lastRenderableRow, lastRenderableColumn))
                continue;
            if (!GridDrawingObjectPlanner.TryCreateDrawingAnchorRect(
                    metricLookups.Rows,
                    metricLookups.Columns,
                    anchor,
                    ActualRowHeaderWidth,
                    EffectiveColHeaderHeight,
                    out var rect))
                continue;
            if (!IntersectsDrawingViewport(rect, 0, visibleRight, visibleBottom))
                continue;

            DrawOleObjectPreview(dc, OleObjectPreviewPlanner.GetPlan(oleObject), rect, pixelsPerDip);
        }
    }

    private void RenderOleObject(DrawingContext dc, OleObjectModel ole)
    {
        var rect = TryGetOleObjectRect(ole);
        if (!rect.IsEmpty)
            DrawOleObjectPreview(dc, OleObjectPreviewPlanner.GetPlan(ole), rect, VisualTreeHelper.GetDpi(this).PixelsPerDip);
    }

    private static void DrawOleObjectPreview(DrawingContext dc, OleObjectPreviewPlan plan, Rect rect, double pixelsPerDip)
    {
        switch (plan.Kind)
        {
            case OleObjectPreviewKind.Raster when WpfBitmapImageLoader.TryLoad(plan.RasterBytes, out var image) && image is not null:
                dc.DrawImage(image, rect);
                return;
            case OleObjectPreviewKind.Metafile when plan.Metafile is { } drawing:
                WpfMetafileRenderer.Draw(dc, drawing, rect, pixelsPerDip);
                return;
        }

        var outline = new Rect(rect.X + 0.5, rect.Y + 0.5, Math.Max(0, rect.Width - 1), Math.Max(0, rect.Height - 1));
        dc.DrawRectangle(OlePlaceholderFillBrush, OlePlaceholderPen, outline);
        var text = new FormattedText(
            plan.Label,
            CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            new Typeface("Segoe UI"),
            11,
            OlePlaceholderTextBrush,
            pixelsPerDip)
        {
            MaxTextWidth = Math.Max(1, rect.Width - 8),
            MaxTextHeight = Math.Max(1, rect.Height - 8),
            TextAlignment = TextAlignment.Center,
        };
        dc.DrawText(text, new Point(rect.X + 4, rect.Y + Math.Max(4, (rect.Height - text.Height) / 2)));
    }
}

/// <summary>Replays a decoded <see cref="MetafileDrawing"/> onto a WPF drawing context.</summary>
internal static class WpfMetafileRenderer
{
    private static readonly ConditionalWeakTable<MetafileImageCommand, BitmapSource?> Bitmaps = new();

    public static void Draw(DrawingContext dc, MetafileDrawing drawing, Rect destination, double pixelsPerDip)
    {
        if (drawing.Bounds.Width <= 0 || drawing.Bounds.Height <= 0 || destination.Width <= 0 || destination.Height <= 0)
            return;

        var matrix = new Matrix();
        matrix.Translate(-drawing.Bounds.X, -drawing.Bounds.Y);
        matrix.Scale(destination.Width / drawing.Bounds.Width, destination.Height / drawing.Bounds.Height);
        matrix.Translate(destination.X, destination.Y);

        dc.PushClip(new RectangleGeometry(destination));
        dc.PushTransform(new MatrixTransform(matrix));
        foreach (var command in drawing.Commands)
        {
            switch (command)
            {
                case MetafilePathCommand path:
                    DrawPath(dc, path);
                    break;
                case MetafileTextCommand text:
                    DrawText(dc, text, pixelsPerDip);
                    break;
                case MetafileImageCommand image:
                    DrawImage(dc, image);
                    break;
            }
        }

        dc.Pop();
        dc.Pop();
    }

    private static Color ToColor(MetafileColor color) => Color.FromArgb(color.A, color.R, color.G, color.B);

    private static Brush Frozen(Brush brush)
    {
        brush.Freeze();
        return brush;
    }

    private static void DrawPath(DrawingContext dc, MetafilePathCommand path)
    {
        var geometry = new StreamGeometry { FillRule = path.EvenOddFill ? FillRule.EvenOdd : FillRule.Nonzero };
        using (var ctx = geometry.Open())
        {
            foreach (var figure in path.Figures)
            {
                if (figure.Points.Count < 2)
                    continue;
                ctx.BeginFigure(new Point(figure.Points[0].X, figure.Points[0].Y), path.Fill is not null, figure.IsClosed);
                for (var i = 1; i < figure.Points.Count; i++)
                    ctx.LineTo(new Point(figure.Points[i].X, figure.Points[i].Y), isStroked: true, isSmoothJoin: false);
            }
        }

        geometry.Freeze();
        var fill = path.Fill is { } f ? Frozen(new SolidColorBrush(ToColor(f))) : null;
        Pen? pen = null;
        if (path.Stroke is { } s)
        {
            pen = new Pen(Frozen(new SolidColorBrush(ToColor(s))), path.StrokeWidth);
            pen.Freeze();
        }

        dc.DrawGeometry(fill, pen, geometry);
    }

    private static void DrawText(DrawingContext dc, MetafileTextCommand text, double pixelsPerDip)
    {
        if (text.EmHeight <= 0)
            return;
        var typeface = new Typeface(
            new FontFamily(text.FontFamily),
            text.Italic ? FontStyles.Italic : FontStyles.Normal,
            FontWeight.FromOpenTypeWeight(Math.Clamp(text.FontWeight, 1, 999)),
            FontStretches.Normal);
        var formatted = new FormattedText(
            text.Text,
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            typeface,
            text.EmHeight,
            Frozen(new SolidColorBrush(ToColor(text.Color))),
            pixelsPerDip);
        if (text.Underline)
            formatted.SetTextDecorations(TextDecorations.Underline);

        var width = formatted.WidthIncludingTrailingWhitespace;
        var stretch = text.AdvanceWidth > 0 && width > 0 ? text.AdvanceWidth / width : 1;
        if (stretch < 0.5 || stretch > 2)
            stretch = 1;
        var drawnWidth = width * stretch;
        var dx = text.Anchor switch
        {
            MetafileTextAnchor.Center => -drawnWidth / 2,
            MetafileTextAnchor.Right => -drawnWidth,
            _ => 0,
        };
        var dy = text.Baseline switch
        {
            MetafileTextBaseline.Baseline => -formatted.Baseline,
            MetafileTextBaseline.Bottom => -formatted.Height,
            _ => 0,
        };

        var matrix = new Matrix();
        matrix.Scale(stretch, 1);
        matrix.Translate(dx, dy);
        matrix.Rotate(text.AngleDegrees);
        matrix.Translate(text.X, text.Y);
        dc.PushTransform(new MatrixTransform(matrix));
        dc.DrawText(formatted, new Point(0, 0));
        dc.Pop();
    }

    private static void DrawImage(DrawingContext dc, MetafileImageCommand image)
    {
        var dest = new Rect(image.Destination.X, image.Destination.Y, image.Destination.Width, image.Destination.Height);
        if (dest.Width <= 0 || dest.Height <= 0)
            return;

        var bitmap = Bitmaps.GetValue(image, CreateBitmap);
        if (bitmap is not null)
            dc.DrawImage(bitmap, dest);
    }

    private static BitmapSource? CreateBitmap(MetafileImageCommand image)
    {
        try
        {
            if (image.EncodedImage is { Length: > 0 } encoded)
                return WpfBitmapImageLoader.TryLoad(encoded, out var source) ? source as BitmapSource : null;

            if (image.Pixels is not { } pixels || image.PixelWidth <= 0 || image.PixelHeight <= 0)
                return null;

            var bitmap = BitmapSource.Create(
                image.PixelWidth,
                image.PixelHeight,
                96,
                96,
                PixelFormats.Bgra32,
                null,
                pixels,
                image.PixelWidth * 4);
            bitmap.Freeze();
            return bitmap;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or NotSupportedException)
        {
            return null;
        }
    }
}
