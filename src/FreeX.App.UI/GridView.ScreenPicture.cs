using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FreeX.Core.Model;

namespace FreeX.App.UI;

public partial class GridView
{
    /// <summary>
    /// Renders the selected range's worksheet surface with the same cell paint routines as the
    /// live grid, while leaving selection, headers, editing adornments, and other UI chrome out.
    /// The caller supplies a preflighted and range-trimmed viewport.
    /// </summary>
    public BitmapSource? RenderScreenPictureSurface(
        ViewportModel viewport,
        int pixelWidth,
        int pixelHeight)
    {
        if (viewport.RowMetrics.Count == 0 || viewport.ColMetrics.Count == 0 ||
            pixelWidth <= 0 || pixelHeight <= 0)
        {
            return null;
        }

        var zoom = ZoomFactor > 0 ? ZoomFactor : 1.0;
        var logicalWidth = viewport.ColMetrics[^1].LeftOffset + viewport.ColMetrics[^1].Width;
        var logicalHeight = viewport.RowMetrics[^1].TopOffset + viewport.RowMetrics[^1].Height;
        if (!double.IsFinite(logicalWidth) || !double.IsFinite(logicalHeight) || logicalWidth <= 0 || logicalHeight <= 0)
            return null;

        var previousViewport = Viewport;
        var previousHeaders = ShowHeaders;
        var previousWidthOverride = _renderSurfaceWidthOverride;
        var previousHeightOverride = _renderSurfaceHeightOverride;
        try
        {
            Viewport = viewport;
            ShowHeaders = false;
            _renderSurfaceWidthOverride = logicalWidth;
            _renderSurfaceHeightOverride = logicalHeight;
            RebuildMergeLookup();

            var visual = new DrawingVisual();
            using (var context = visual.RenderOpen())
            {
                context.PushTransform(new ScaleTransform(zoom, zoom));
                context.DrawRectangle(
                    Brushes.White,
                    null,
                    new Rect(0, 0, pixelWidth / zoom, pixelHeight / zoom));
                context.PushClip(new RectangleGeometry(new Rect(0, 0, logicalWidth, logicalHeight)));
                RenderWorksheetBackground(context);
                RenderGridLines(context);
                RenderCells(context);
                RenderSplitPaneCells(context);
                RenderPivotRowLabelAdornments(context);
                RenderPivotColumnLabelAdornments(context);
                RenderSparklines(context);
                RenderDrawingObjectLayers(context);
                context.Pop();
                context.Pop();
            }

            var bitmap = new RenderTargetBitmap(
                pixelWidth,
                pixelHeight,
                96,
                96,
                PixelFormats.Pbgra32);
            bitmap.Render(visual);
            bitmap.Freeze();
            return bitmap;
        }
        finally
        {
            _renderSurfaceWidthOverride = previousWidthOverride;
            _renderSurfaceHeightOverride = previousHeightOverride;
            ShowHeaders = previousHeaders;
            Viewport = previousViewport;
            RebuildMergeLookup();
        }
    }
}
