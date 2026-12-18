using FreeX.Core.Model;

namespace FreeX.Core.Commands;

public sealed class SetChartPointFormatCommand(
    SheetId sheetId,
    Guid chartId,
    int seriesIndex,
    int pointIndex,
    ChartPointFillFormat? fill,
    ChartPointMarkerFormat? marker) : IWorkbookCommand
{
    private List<ChartPointFillFormat>? previousFills;
    private List<ChartPointMarkerFormat>? previousMarkers;

    public string Label => "Format Data Point";

    public CommandOutcome Apply(ICommandContext ctx)
    {
        var sheet = ctx.GetSheet(sheetId);
        if (!ChartCommandGuards.TryFindChart(sheet, chartId, out var chart))
            return ChartCommandGuards.ChartNotFound();
        if (ChartCommandGuards.RejectIfEditObjectsBlocked(sheet, chart) is { } blocked)
            return blocked;
        if (seriesIndex < 0 || seriesIndex >= ChartTypeSupport.GetDataSeriesCount(chart) ||
            pointIndex < 0 || pointIndex >= ChartTypeSupport.GetDataPointCount(chart) ||
            fill is not null && (fill.SeriesIndex != seriesIndex || fill.PointIndex != pointIndex) ||
            marker is not null && (marker.SeriesIndex != seriesIndex || marker.PointIndex != pointIndex ||
                marker.MarkerSize is { } size && (!double.IsFinite(size) || size <= 0) ||
                marker.BorderThickness is { } width && (!double.IsFinite(width) || width < 0) ||
                marker.FillAlpha is { } fillAlpha && (!double.IsFinite(fillAlpha) || fillAlpha < 0 || fillAlpha > 1) ||
                marker.BorderAlpha is { } borderAlpha && (!double.IsFinite(borderAlpha) || borderAlpha < 0 || borderAlpha > 1)) ||
            fill?.FillAlpha is { } pointAlpha && (!double.IsFinite(pointAlpha) || pointAlpha < 0 || pointAlpha > 1))
            return new CommandOutcome(false, "Invalid chart point.");

        var fills = chart.PointFillColors.Where(p => p.SeriesIndex != seriesIndex || p.PointIndex != pointIndex).ToList();
        var markers = chart.PointMarkerFormats.Where(p => p.SeriesIndex != seriesIndex || p.PointIndex != pointIndex).ToList();
        if (fill is not null) fills.Add(fill);
        if (marker is not null) markers.Add(marker);
        if (chart.PointFillColors.Where(p => p.SeriesIndex == seriesIndex && p.PointIndex == pointIndex)
                .SequenceEqual(fill is null ? [] : new[] { fill }) &&
            chart.PointMarkerFormats.Where(p => p.SeriesIndex == seriesIndex && p.PointIndex == pointIndex)
                .SequenceEqual(marker is null ? [] : new[] { marker }))
            return new CommandOutcome(true, IsNoOp: true);

        previousFills = chart.PointFillColors.ToList();
        previousMarkers = chart.PointMarkerFormats.ToList();
        chart.PointFillColors = fills;
        chart.PointMarkerFormats = markers;
        return new CommandOutcome(true, AffectedCells: [chart.DataRange.Start]);
    }

    public void Revert(ICommandContext ctx)
    {
        if (previousFills is null || previousMarkers is null ||
            !ChartCommandGuards.TryFindChart(ctx.GetSheet(sheetId), chartId, out var chart))
            return;
        chart.PointFillColors = previousFills;
        chart.PointMarkerFormats = previousMarkers;
        previousFills = null;
        previousMarkers = null;
    }
}
