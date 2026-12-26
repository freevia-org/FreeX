using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using FreeX.App.Presentation.FormulaAuditing;
using FreeX.App.Presentation.Rendering;
using FreeX.App.Services;
using FreeX.Core.Calc;
using FreeX.Core.Commands;
using FreeX.Core.Model;
using Free.Shared.AppServices;
using Free.Shared.Shell.Avalonia;

namespace FreeX.App.Avalonia;

public sealed partial class MainWindow
{
    // Trace arrows are an in-memory overlay only: we keep the active arrow set in this field and
    // redraw it on every overlay rebuild (RefreshShell -> BuildSheetGrid -> BuildDrawingObjectOverlay).
    // Persisting across recalcs is intentionally out of scope for v1.
    private readonly List<FormulaTraceArrow> _formulaTraceArrows = new();

    private void TraceFormulaPrecedents() => TraceFormulaPrecedentsForCell(_session.SelectedRange.Start);

    private void TraceFormulaPrecedentsForCell(CellAddress activeCell)
    {
        var workbook = _session.Workbook;
        var added = FormulaTraceArrowPlanner.GetNextPrecedentTraceArrows(workbook, activeCell, _formulaTraceArrows);

        if (added.Count == 0)
        {
            var address = FormulaAuditFormatter.FormatAddress(workbook, activeCell);
            var message = FormulaAuditingService.GetDirectPrecedents(workbook, activeCell).Count > 0
                ? $"{address} has no more precedent cells to trace."
                : FormulaAuditingService.HasExternalPrecedentReference(workbook, activeCell)
                    ? $"{address} references another workbook. FreeX cannot trace precedents outside this workbook."
                    : $"{address} has no direct precedents.";
            ShowFormulaTraceInfo(message, "Trace Precedents");
            return;
        }

        _formulaTraceArrows.AddRange(added);
        RefreshShell(UiText.Format(
            added.Count == 1 ? "TableLoc_TracedPrecedentArrowsOne" : "TableLoc_TracedPrecedentArrowsMany",
            added.Count));
    }

    private void TraceFormulaDependents()
    {
        var workbook = _session.Workbook;
        var activeCell = _session.SelectedRange.Start;
        var added = FormulaTraceArrowPlanner.GetNextDependentTraceArrows(workbook, activeCell, _formulaTraceArrows);

        if (added.Count == 0)
        {
            var address = FormulaAuditFormatter.FormatAddress(workbook, activeCell);
            ShowFormulaTraceInfo(FormulaAuditingService.GetDirectDependents(workbook, activeCell).Count == 0
                ? $"{address} has no direct dependents."
                : $"{address} has no more dependent cells to trace.", "Trace Dependents");
            return;
        }

        _formulaTraceArrows.AddRange(added);
        RefreshShell(UiText.Format(
            added.Count == 1 ? "TableLoc_TracedDependentArrowsOne" : "TableLoc_TracedDependentArrowsMany",
            added.Count));
    }

    private void RemoveFormulaTraceArrows()
    {
        if (_formulaTraceArrows.Count == 0)
        {
            ShowFormulaTraceInfo(UiText.Get("MainWindowMessage_TraceArrowsNoneToRemove"),
                UiText.Get("MainWindow_Content_RemoveArrows"));
            return;
        }

        _formulaTraceArrows.Clear();
        RefreshShell(UiText.Get("TableLoc_RemovedAllTraceArrows"));
    }

    private void InvalidateFormulaTracesAfterEdit(WorkbookCellEditResult result)
    {
        if (result.Success && !result.IsNoOp &&
            (result.InvalidatesFormulaTraceArrows || result.ClipboardCutMoveCompleted))
            ClearFormulaTraceArrowsAfterStructuralEdit();
    }

    private void ShowFormulaTraceInfo(string message, string title)
    {
        Action<string, string>? handler = null;
        ResolveFormulaTraceInfoHandler(ref handler);
        if (handler is not null)
        {
            handler(message, title);
            return;
        }
        if (!IsVisible || string.IsNullOrWhiteSpace(title))
        {
            RefreshShell(message);
            return;
        }

        AvaloniaSynchronousUserMessageDialog.ShowMessage(this,
            new UserMessageRequest(message, title, UserMessageButtons.Ok, UserMessageIcon.Information),
            UserMessageResult.Ok);
    }

    partial void ResolveFormulaTraceInfoHandler(ref Action<string, string>? handler);

    // Called from BuildDrawingObjectOverlay so the portable trace plan is painted onto the same
    // overlay Canvas that hosts charts and drawing objects.
    private void AddFormulaTraceArrowOverlay(Canvas overlay, ViewportModel viewport)
    {
        if (_formulaTraceArrows.Count == 0)
            return;

        var showHeadings = _session.IsShowingHeadings;
        var zoomFactor = GetActiveZoomFactor();
        var activeSheetId = _session.ActiveSheet.Id;
        var projection = CreateFormulaTraceProjection(viewport, showHeadings, zoomFactor);
        var layouts = FormulaTraceOverlayPlanner.CalculateLayouts(
            ProjectFormulaTraceViewport(viewport),
            _formulaTraceArrows,
            activeSheetId,
            projection,
            FormulaTraceOverlayProfiles.Avalonia);

        if (layouts.Count == 0)
            return;

        var arrowVisual = new FormulaTraceArrowControl(layouts)
        {
            Width = overlay.Width,
            Height = overlay.Height,
            IsHitTestVisible = false,
        };
        Canvas.SetLeft(arrowVisual, 0);
        Canvas.SetTop(arrowVisual, 0);
        overlay.Children.Add(arrowVisual);
    }

    // The worksheet grid includes pinned split panes ahead of the scrollable metrics.
    // Trace markers and their hit tests must use the same visible coordinates.
    internal static ViewportModel ProjectFormulaTraceViewport(ViewportModel viewport) =>
        viewport.SplitPanes is null ? viewport : viewport with
        {
            RowMetrics = ViewportGeometryPlanner.ProjectRows(viewport, includeOverlappingMainMetrics: true),
            ColMetrics = ViewportGeometryPlanner.ProjectColumns(viewport, includeOverlappingMainMetrics: true)
        };

    internal static FormulaTraceViewportProjection CreateFormulaTraceProjection(
        ViewportModel viewport, bool showHeadings, double zoomFactor) =>
        FormulaTraceViewportProjection.FromSequentialVisibleMetrics(
            showHeadings ? GetRowHeaderWidth(viewport, zoomFactor) : 0,
            showHeadings ? GetColumnHeaderHeight(viewport, zoomFactor) : 0,
            zoomFactor, MinimumDisplayedColumnWidth, MinimumDisplayedRowHeight) with
        {
            PreferLastMetricOccurrence = viewport.SplitPanes is not null
        };

    private bool TryNavigateFormulaTraceMarker(PointerPressedEventArgs args)
    {
        if (_formulaTraceArrows.Count == 0 || _session.FormulaEditAddress is not null ||
            _inlineCellEditor is not null)
            return false;

        var viewport = _session.Viewport;
        var projection = CreateFormulaTraceProjection(viewport, _session.IsShowingHeadings, GetActiveZoomFactor());
        var point = args.GetPosition(_sheetGridHost);
        var target = FormulaTraceOverlayPlanner.HitTestMarker(
            ProjectFormulaTraceViewport(viewport), _formulaTraceArrows, _session.ActiveSheet.Id, projection,
            FormulaTraceOverlayProfiles.Avalonia, new(point.X, point.Y));
        if (target is not { } address)
            return false;

        var result = _session.GoToCell(address);
        if (!result.Success)
            return false;

        RefreshShell(UiText.Get("MainLoc_Ready"));
        _sheetGridHost.Focus();
        return true;
    }

    private sealed class FormulaTraceArrowControl : Control
    {
        private static readonly FormulaTraceOverlayStyle Style = FormulaTraceOverlayProfiles.Avalonia.Style;
        private static readonly IBrush PrecedentBrush = CreateBrush(Style.PrecedentColor);
        private static readonly IBrush DependentBrush = CreateBrush(Style.DependentColor);

        private readonly IReadOnlyList<FormulaTraceArrowLayout> _layouts;

        public FormulaTraceArrowControl(IReadOnlyList<FormulaTraceArrowLayout> layouts)
        {
            _layouts = layouts;
        }

        public override void Render(DrawingContext context)
        {
            foreach (var layout in _layouts)
            {
                var brush = ResolveBrush(Style.ResolveColor(layout.ArrowKind));
                var pen = new Pen(brush, Style.StrokeWidth);
                var start = ToAvaloniaPoint(layout.Start);
                var end = ToAvaloniaPoint(layout.End);

                if (layout.Kind != FormulaTraceArrowLayoutKind.VisibleArrow)
                {
                    context.DrawEllipse(brush, null, start, Style.EndpointMarkerRadius, Style.EndpointMarkerRadius);
                    if (layout.Kind == FormulaTraceArrowLayoutKind.CrossSheetMarker)
                        context.DrawEllipse(null, pen, start, Style.CrossSheetRingRadius, Style.CrossSheetRingRadius);
                    continue;
                }

                context.DrawLine(pen, start, end);

                if (Style.SourceMarkerRadius > 0)
                    context.DrawEllipse(brush, null, start, Style.SourceMarkerRadius, Style.SourceMarkerRadius);

                // Filled triangular arrowhead pointing at the target cell.
                DrawArrowHead(context, brush, layout.Start, layout.End);
            }
        }

        private static void DrawArrowHead(
            DrawingContext context,
            IBrush brush,
            LayoutPoint start,
            LayoutPoint end)
        {
            var arrowHead = FormulaTraceOverlayGeometryPlanner.CalculateArrowHead(start, end, Style);
            if (!arrowHead.IsVisible)
                return;

            var geometry = new StreamGeometry();
            using (var ctx = geometry.Open())
            {
                ctx.BeginFigure(ToAvaloniaPoint(arrowHead.Tip), isFilled: true);
                ctx.LineTo(ToAvaloniaPoint(arrowHead.Left));
                ctx.LineTo(ToAvaloniaPoint(arrowHead.Right));
                ctx.EndFigure(isClosed: true);
            }

            context.DrawGeometry(brush, null, geometry);
        }

        private static IBrush CreateBrush(FormulaTraceColor color) =>
            new ImmutableSolidColorBrush(Color.FromRgb(color.R, color.G, color.B));

        private static IBrush ResolveBrush(FormulaTraceColor color) =>
            color == Style.DependentColor ? DependentBrush : PrecedentBrush;

        private static Point ToAvaloniaPoint(LayoutPoint point) => new(point.X, point.Y);
    }
}
