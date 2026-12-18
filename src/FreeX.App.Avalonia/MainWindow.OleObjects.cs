using System;
using System.Collections.Generic;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Controls.Shapes;
using Avalonia.Media.Imaging;
using Avalonia.Media.Immutable;
using Avalonia.Platform;
using FreeX.App.Presentation.Drawing;
using FreeX.App.Presentation.Drawing.Metafile;
using FreeX.App.Presentation.DrawingInteraction;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia;

public sealed partial class MainWindow
{
    // Embedded/linked OLE objects: draw each object's cached preview picture (EMF or raster)
    // stretched to its anchor, positioned with the same anchor path slicers and form controls use.
    private void AddOleObjectOverlays(Canvas overlay, ViewportModel viewport)
    {
        var sheet = _session.ActiveSheet;
        if (sheet.OleObjects is not { Count: > 0 })
            return;

        var showHeadings = _session.IsShowingHeadings;
        var zoomFactor = GetActiveZoomFactor();
        foreach (var oleObject in sheet.OleObjects)
        {
            if (!oleObject.IsVisible)
                continue;
            if (!OleObjectPreviewPlanner.TryCreateAnchorRange(oleObject, out var anchor) || anchor is null)
                continue;
            foreach (var (bounds, clip) in ResolveDrawingPaneBounds(sheet, viewport, anchor, showHeadings,
                         zoomFactor, wholeCells: false, minimumWidth: 1, minimumHeight: 1, showFormulas: _session.IsShowingFormulas))
            {
                var visual = new OleObjectPreviewVisual(OleObjectPreviewPlanner.GetPlan(oleObject))
                {
                    Width = Math.Max(1, bounds.Width),
                    Height = Math.Max(1, bounds.Height),
                    IsHitTestVisible = true,
                };
                ClipDrawingToWorksheet(visual, viewport, showHeadings, zoomFactor, bounds);
                var drawingObject = new DrawingObjectBounds(
                    SelectionPaneObjectKind.OleObject, oleObject.Id, "Object",
                    anchor.From.Row + 1, anchor.From.Column + 1, bounds.Left, bounds.Top, bounds.Width, bounds.Height);
                visual.PointerPressed += (_, args) =>
                {
                    var point = args.GetCurrentPoint(visual);
                    if (!point.Properties.IsLeftButtonPressed && !point.Properties.IsRightButtonPressed)
                        return;
                    if (point.Properties.IsRightButtonPressed)
                    {
                        HandleDrawingObjectPointerContext(drawingObject, visual, args);
                        return;
                    }
                    if (point.Properties.IsLeftButtonPressed && IsSelectedDrawingObject(drawingObject))
                    {
                        BeginOleObjectDrag(visual, overlay, args, oleObject.Id, viewport,
                            new LayoutRect(bounds.Left, bounds.Top, bounds.Width, bounds.Height), ObjectDragKind.Move);
                        return;
                    }
                    SelectDrawingObject(drawingObject);
                    args.Handled = true;
                };
                Canvas.SetLeft(visual, bounds.Left);
                Canvas.SetTop(visual, bounds.Top);
                var layer = GetDrawingPaneLayer(overlay, viewport, clip, showHeadings, zoomFactor);
                (layer == overlay ? (Control)visual : layer).Tag =
                    new DrawingObjectZOrderEntry(SelectionPaneObjectKind.OleObject, oleObject.Id);
                layer.Children.Add(visual);
                if (IsSelectedDrawingObject(drawingObject))
                    AddOleObjectResizeHandles(overlay, viewport, oleObject.Id,
                        new LayoutRect(bounds.Left, bounds.Top, bounds.Width, bounds.Height));
            }
        }
    }
}

/// <summary>Draws one OLE object's cached preview (or a framed placeholder when it has none).</summary>
internal sealed class OleObjectPreviewVisual : Control, IDisposable
{
    private static readonly IBrush PlaceholderFill = Brushes.White;
    private static readonly IPen PlaceholderPen = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromRgb(128, 128, 128)), 1);
    private static readonly IBrush PlaceholderText = new ImmutableSolidColorBrush(Color.FromRgb(64, 64, 64));

    private readonly OleObjectPreviewPlan _plan;
    private Bitmap? _raster;

    public OleObjectPreviewVisual(OleObjectPreviewPlan plan)
    {
        _plan = plan;
        if (plan is { Kind: OleObjectPreviewKind.Raster, RasterBytes: { } bytes })
        {
            try
            {
                using var stream = new MemoryStream(bytes);
                _raster = new Bitmap(stream);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidDataException or NotSupportedException or InvalidOperationException)
            {
                _raster = null;
            }
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Dispose();
    }

    public void Dispose()
    {
        _raster?.Dispose();
        _raster = null;
    }

    public override void Render(DrawingContext context)
    {
        var rect = new Rect(0, 0, Bounds.Width, Bounds.Height);
        if (_raster is not null)
        {
            context.DrawImage(_raster, new Rect(_raster.Size), rect);
            return;
        }

        if (_plan is { Kind: OleObjectPreviewKind.Metafile, Metafile: { } drawing })
        {
            AvaloniaMetafileRenderer.Draw(context, drawing, rect);
            return;
        }

        context.DrawRectangle(PlaceholderFill, PlaceholderPen, rect.Deflate(0.5));
        var text = new FormattedText(
            _plan.Label,
            System.Globalization.CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            Typeface.Default,
            11,
            PlaceholderText)
        {
            MaxTextWidth = Math.Max(1, rect.Width - 8),
            MaxTextHeight = Math.Max(1, rect.Height - 8),
            TextAlignment = TextAlignment.Center,
        };
        context.DrawText(text, new Point(4, Math.Max(4, (rect.Height - text.Height) / 2)));
    }
}

/// <summary>Replays a decoded <see cref="MetafileDrawing"/> onto an Avalonia drawing context.</summary>
internal static class AvaloniaMetafileRenderer
{
    public static void Draw(DrawingContext context, MetafileDrawing drawing, Rect destination)
    {
        if (drawing.Bounds.Width <= 0 || drawing.Bounds.Height <= 0 || destination.Width <= 0 || destination.Height <= 0)
            return;

        var scaleX = destination.Width / drawing.Bounds.Width;
        var scaleY = destination.Height / drawing.Bounds.Height;
        var transform = Matrix.CreateTranslation(-drawing.Bounds.X, -drawing.Bounds.Y) *
                        Matrix.CreateScale(scaleX, scaleY) *
                        Matrix.CreateTranslation(destination.X, destination.Y);

        using var clip = context.PushClip(destination);
        using var push = context.PushTransform(transform);
        foreach (var command in drawing.Commands)
        {
            switch (command)
            {
                case MetafilePathCommand path:
                    DrawPath(context, path);
                    break;
                case MetafileTextCommand text:
                    DrawText(context, text);
                    break;
                case MetafileImageCommand image:
                    DrawImage(context, image);
                    break;
            }
        }
    }

    private static Color ToColor(MetafileColor color) => Color.FromArgb(color.A, color.R, color.G, color.B);

    private static void DrawPath(DrawingContext context, MetafilePathCommand path)
    {
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.SetFillRule(path.EvenOddFill ? FillRule.EvenOdd : FillRule.NonZero);
            foreach (var figure in path.Figures)
            {
                if (figure.Points.Count < 2)
                    continue;
                ctx.BeginFigure(new Point(figure.Points[0].X, figure.Points[0].Y), path.Fill is not null);
                for (var i = 1; i < figure.Points.Count; i++)
                    ctx.LineTo(new Point(figure.Points[i].X, figure.Points[i].Y));
                ctx.EndFigure(figure.IsClosed);
            }
        }

        IBrush? fill = path.Fill is { } f ? new ImmutableSolidColorBrush(ToColor(f)) : null;
        IPen? pen = path.Stroke is { } s ? new ImmutablePen(new ImmutableSolidColorBrush(ToColor(s)), path.StrokeWidth) : null;
        context.DrawGeometry(fill, pen, geometry);
    }

    private static void DrawText(DrawingContext context, MetafileTextCommand text)
    {
        if (text.EmHeight <= 0)
            return;
        var typeface = new Typeface(
            new FontFamily(text.FontFamily),
            text.Italic ? FontStyle.Italic : FontStyle.Normal,
            (FontWeight)Math.Clamp(text.FontWeight, 1, 999));
        var formatted = new FormattedText(
            text.Text,
            System.Globalization.CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            typeface,
            text.EmHeight,
            new ImmutableSolidColorBrush(ToColor(text.Color)));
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

        var transform = Matrix.CreateScale(stretch, 1) *
                        Matrix.CreateTranslation(dx, dy) *
                        Matrix.CreateRotation(text.AngleDegrees * Math.PI / 180) *
                        Matrix.CreateTranslation(text.X, text.Y);
        using var push = context.PushTransform(transform);
        context.DrawText(formatted, new Point(0, 0));
    }

    // Decoded bitmaps live as long as their command (which the preview plan cache keeps per object),
    // so repaints reuse them and the compositor never sees a disposed bitmap.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<MetafileImageCommand, Bitmap?> Bitmaps = new();

    private static void DrawImage(DrawingContext context, MetafileImageCommand image)
    {
        var dest = new Rect(image.Destination.X, image.Destination.Y, image.Destination.Width, image.Destination.Height);
        if (dest.Width <= 0 || dest.Height <= 0)
            return;

        var bitmap = Bitmaps.GetValue(image, CreateBitmap);
        if (bitmap is not null)
            context.DrawImage(bitmap, new Rect(bitmap.Size), dest);
    }

    private static Bitmap? CreateBitmap(MetafileImageCommand image)
    {
        try
        {
            if (image.EncodedImage is { Length: > 0 } encoded)
            {
                using var stream = new MemoryStream(encoded);
                return new Bitmap(stream);
            }

            if (image.Pixels is not { } pixels || image.PixelWidth <= 0 || image.PixelHeight <= 0)
                return null;

            var writeable = new WriteableBitmap(
                new PixelSize(image.PixelWidth, image.PixelHeight),
                new Vector(96, 96),
                PixelFormat.Bgra8888,
                AlphaFormat.Unpremul);
            using (var buffer = writeable.Lock())
            {
                for (var y = 0; y < image.PixelHeight; y++)
                {
                    System.Runtime.InteropServices.Marshal.Copy(
                        pixels,
                        y * image.PixelWidth * 4,
                        buffer.Address + y * buffer.RowBytes,
                        image.PixelWidth * 4);
                }
            }

            return writeable;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidDataException or NotSupportedException or InvalidOperationException)
        {
            // An undecodable embedded bitmap is skipped; the rest of the preview still draws.
            return null;
        }
    }
}
