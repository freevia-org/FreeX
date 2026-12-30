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
using Free.Shared.Metafiles;
using Free.Shared.Metafiles.Avalonia;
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
