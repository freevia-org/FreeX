using System.Globalization;
using FreeX.App.Presentation.Charts;
using FreeX.App.Presentation.ConditionalFormatting;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.PageLayout;

/// <summary>The text measurement result needed to make print-chart overlay placement decisions.</summary>
public readonly record struct PrintChartOverlayTextMetrics(
    double Width,
    double WidthIncludingTrailingWhitespace);

/// <summary>Measures one print-chart overlay text run at the requested font size.</summary>
public delegate PrintChartOverlayTextMetrics PrintChartTextMeasure(string text, double fontSize);

public enum PrintChartTextOverlayRole
{
    Unknown,
    ChartTitle,
    CategoryAxisTitle,
    ValueAxisTitle,
    SecondaryAxisTitle,
    LegendEntry,
    CategoryTickLabel,
    ValueTickLabel,
    DataLabel
}

/// <summary>One selectable text overlay for a printed chart, in page-space device-independent units.</summary>
public sealed record PrintChartTextOverlayPlan(
    string Text,
    double X,
    double Y,
    double FontSize,
    PresentationRgb Color,
    double RotationDegrees,
    PrintChartTextOverlayRole Role = PrintChartTextOverlayRole.Unknown,
    bool Bold = false,
    bool Italic = false);

/// <summary>
/// UI-free planning for selectable text overlays over printed chart bitmaps. Renderers still own
/// chart bitmap rendering, platform text measurement, and PDF/native overlay realization; this
/// planner owns the content, chart-family branching, truncation, and placement policy.
/// </summary>
public static class PrintChartTextOverlayPlanner
{
    /// <summary>
    /// UI font used for chart-only printable labels and fallback overlays. Avalonia resolves the
    /// same Segoe UI-first chain to Arial on macOS; select that concrete face for the Skia PDF path
    /// so its text measurement and output match the native chart visual.
    /// </summary>
    public static string FontFamily => OperatingSystem.IsMacOS() ? "Arial" : "Segoe UI";
    public const int MaxLegendEntries = 12;
    public const int MaxValueAxisTickLabels = 6;
    public const int MaxDataLabelOverlays = 80;
    public const string Ellipsis = "\u2026";

    private static readonly PresentationRgb Black = new(0, 0, 0);

    private readonly record struct PrintedChartSeries(string Name, int Index, IReadOnlyList<PrintedChartPoint> Points);

    private readonly record struct PrintedChartPoint(string Category, int Index, double Value);

    private readonly record struct PrintedChartValueRange(double Minimum, double Maximum);

    public static IReadOnlyList<PrintChartTextOverlayPlan> Build(
        ChartModel chart,
        WorkbookTheme workbookTheme,
        LayoutRect chartRect,
        IReadOnlyList<ChartDataCell>? chartDataCells,
        IReadOnlyDictionary<(uint Row, uint Col), DisplayCell> pageCellLookup,
        PrintChartTextMeasure measureText,
        Sheet? dataSheet,
        IReadOnlyDictionary<int, ChartSeriesValueData>? liveSeries = null,
        Func<int, string?>? liveNames = null)
    {
        ArgumentNullException.ThrowIfNull(chart);
        ArgumentNullException.ThrowIfNull(workbookTheme);
        ArgumentNullException.ThrowIfNull(pageCellLookup);
        ArgumentNullException.ThrowIfNull(measureText);

        var overlays = new List<PrintChartTextOverlayPlan>();
        AddTitleAndAxisOverlays(overlays, chart, workbookTheme, chartRect, measureText);
        AddNonTitleOverlays(overlays, chart, workbookTheme, chartRect, chartDataCells, pageCellLookup, measureText, dataSheet, liveSeries, liveNames);
        var result = new List<PrintChartTextOverlayPlan>();
        foreach (var overlay in overlays)
        {
            var lines = ChartDataLabelTextPlanner.SplitLines(overlay.Text);
            if (lines.Length == 1)
            {
                result.Add(overlay);
                continue;
            }

            var widths = lines.Select(line => measureText(line, overlay.FontSize).WidthIncludingTrailingWhitespace).ToArray();
            var width = widths.Max();
            var radians = overlay.RotationDegrees * Math.PI / 180;
            var cos = Math.Cos(radians);
            var sin = Math.Sin(radians);
            for (var index = 0; index < lines.Length; index++)
            {
                if (lines[index].Length == 0)
                    continue;
                var dx = (width - widths[index]) / 2;
                var dy = index * overlay.FontSize * 1.2;
                result.Add(overlay with
                {
                    Text = lines[index],
                    X = overlay.X + dx * cos - dy * sin,
                    Y = overlay.Y + dx * sin + dy * cos
                });
            }
        }
        return result;
    }

    private static void AddTitleAndAxisOverlays(
        List<PrintChartTextOverlayPlan> overlays,
        ChartModel chart,
        WorkbookTheme workbookTheme,
        LayoutRect chartRect,
        PrintChartTextMeasure measureText)
    {
        var textInset = Math.Min(8, Math.Max(0, chartRect.Width / 20));
        if (ChartTitleLayoutGeometry.HasSize(chart.TitleLayout) && chartRect.Width > 0 && chartRect.Height > 0 &&
            !string.IsNullOrWhiteSpace(chart.Title))
        {
            var fontSize = NormalizeFontSize(chart.ChartTitleFontSize, 16);
            var naturalWidth = measureText(chart.Title, fontSize).WidthIncludingTrailingWhitespace;
            var box = ChartTitleLayoutGeometry.Resolve(chart.TitleLayout!, chartRect.Width, chartRect.Height,
                Math.Min(naturalWidth, Math.Max(1, chartRect.Width - textInset * 2)), fontSize, textInset);
            fontSize = ChartTitleFit.ResolveFittingFontSize(fontSize, naturalWidth, box.Width, fontSize, box.Height);
            var title = BoundOverlayText(chart.Title, box.Width, fontSize, measureText);
            if (title.Length > 0 && box.Width > 0 && box.Height > 0)
            {
                var width = measureText(title, fontSize).WidthIncludingTrailingWhitespace;
                overlays.Add(CreateOverlay(title, chartRect.Left + box.Left + (box.Width - width) / 2,
                    chartRect.Top + box.Top + Math.Max(0, (box.Height - fontSize) / 2), fontSize,
                    ResolveChartTitleOverlayColor(chart, workbookTheme), 0, PrintChartTextOverlayRole.ChartTitle));
            }
        }
        else AddCenteredOverlay(
            overlays,
            chart.Title,
            chartRect.Left + chartRect.Width / 2,
            chartRect.Top + textInset,
            Math.Max(1, chartRect.Width - textInset * 2),
            NormalizeFontSize(chart.ChartTitleFontSize, 16),
            ResolveChartTitleOverlayColor(chart, workbookTheme),
            rotationDegrees: 0,
            role: PrintChartTextOverlayRole.ChartTitle,
            measureText);
        if (overlays.Count > 0 && overlays[^1].Role == PrintChartTextOverlayRole.ChartTitle)
            overlays[^1] = overlays[^1] with { Bold = chart.ChartTitleBold != false };

        if (!ChartTypeSupport.SupportsAxes(chart.Type))
            return;

        var xAxisFontSize = ChartAxisTitleStyle.FontSize(chart, horizontal: true);
        var yAxisFontSize = ChartAxisTitleStyle.FontSize(chart, horizontal: false);
        if (!chart.HideXAxis)
        {
            if (ChartAxisTitleStyle.Rotation(chart, horizontal: true) is { } rotation)
                AddRotatedAxisOverlay(overlays, chart.XAxisTitle, chartRect, textInset, xAxisFontSize,
                    ResolveAxisTitleOverlayColor(chart, workbookTheme, horizontal: true), rotation,
                    horizontal: true, PrintChartTextOverlayRole.CategoryAxisTitle, measureText);
            else
                AddCenteredOverlay(
                overlays,
                chart.XAxisTitle,
                chartRect.Left + chartRect.Width / 2,
                chartRect.Bottom - xAxisFontSize - textInset,
                Math.Max(1, chartRect.Width - textInset * 2),
                xAxisFontSize,
                ResolveAxisTitleOverlayColor(chart, workbookTheme, horizontal: true),
                rotationDegrees: 0,
                role: PrintChartTextOverlayRole.CategoryAxisTitle,
                measureText);
        }

        if (!chart.HideYAxis)
        {
            if (ChartAxisTitleStyle.Rotation(chart, horizontal: false) is { } rotation)
                AddRotatedAxisOverlay(overlays, chart.YAxisTitle, chartRect, textInset, yAxisFontSize,
                    ResolveAxisTitleOverlayColor(chart, workbookTheme, horizontal: false), rotation,
                    horizontal: false, PrintChartTextOverlayRole.ValueAxisTitle, measureText);
            else
                AddVerticalAxisOverlay(
                overlays,
                chart.YAxisTitle,
                chartRect.Left + textInset,
                chartRect.Top + chartRect.Height / 2,
                Math.Max(1, chartRect.Height - textInset * 2),
                yAxisFontSize,
                ResolveAxisTitleOverlayColor(chart, workbookTheme, horizontal: false),
                PrintChartTextOverlayRole.ValueAxisTitle,
                measureText);
        }

        if (chart.ShowSecondaryAxis && !string.IsNullOrWhiteSpace(chart.SecondaryAxisTitle))
        {
            AddRotatedAxisOverlay(overlays, chart.SecondaryAxisTitle, chartRect, textInset,
                ChartAxisTitleStyle.FontSize(chart, horizontal: false, secondary: true),
                ResolveAxisTitleOverlayColor(chart, workbookTheme, horizontal: false, secondary: true),
                ChartAxisTitleStyle.Rotation(chart, horizontal: false, secondary: true) ?? 90,
                horizontal: false, PrintChartTextOverlayRole.SecondaryAxisTitle, measureText, right: true);
        }

        for (var i = 0; i < overlays.Count; i++)
        {
            var overlay = overlays[i];
            if (overlay.Role == PrintChartTextOverlayRole.ChartTitle && ChartTitleLayoutGeometry.HasSize(chart.TitleLayout) &&
                chartRect.Width > 0 && chartRect.Height > 0)
                continue;
            var manual = overlay.Role switch
            {
                PrintChartTextOverlayRole.ChartTitle => chart.TitleLayout,
                PrintChartTextOverlayRole.CategoryAxisTitle => chart.XAxisTitleLayout,
                PrintChartTextOverlayRole.ValueAxisTitle => chart.YAxisTitleLayout,
                PrintChartTextOverlayRole.SecondaryAxisTitle => chart.SecondaryAxisTitleLayout,
                _ => null,
            };
            if (!ChartManualLayoutGeometry.HasAnyPosition(manual) && !ChartTitleLayoutGeometry.HasSize(manual))
                continue;

            var width = measureText(overlay.Text, overlay.FontSize).WidthIncludingTrailingWhitespace;
            var height = overlay.FontSize;
            var radians = overlay.RotationDegrees * Math.PI / 180;
            var cos = Math.Cos(radians);
            var sin = Math.Sin(radians);
            var minX = Math.Min(0, width * cos) + Math.Min(0, -height * sin);
            var minY = Math.Min(0, width * sin) + Math.Min(0, height * cos);
            var (rotatedWidth, rotatedHeight) = ChartAxisTitleStyle.RotatedSize(width, height, overlay.RotationDegrees);
            var automatic = new LayoutPoint(overlay.X + minX - chartRect.Left, overlay.Y + minY - chartRect.Top);
            if (ChartTitleLayoutGeometry.HasSize(manual) &&
                ChartManualLayoutGeometry.TryResolveRect(manual, chartRect.Width, chartRect.Height,
                    new LayoutRect(automatic.X, automatic.Y, rotatedWidth, rotatedHeight), out var sized))
            {
                var box = ChartManualLayoutGeometry.ClampInside(new LayoutRect(sized.Left, sized.Top,
                    Math.Clamp(sized.Width, 0, chartRect.Width), Math.Clamp(sized.Height, 0, chartRect.Height)),
                    chartRect.Width, chartRect.Height);
                var font = ChartTitleFit.ResolveFittingFontSize(overlay.FontSize, rotatedWidth, box.Width, rotatedHeight, box.Height);
                var fittedWidth = measureText(overlay.Text, font).WidthIncludingTrailingWhitespace;
                var (fittedRotatedWidth, fittedRotatedHeight) = ChartAxisTitleStyle.RotatedSize(fittedWidth, font, overlay.RotationDegrees);
                var fittedMinX = Math.Min(0, fittedWidth * cos) + Math.Min(0, -font * sin);
                var fittedMinY = Math.Min(0, fittedWidth * sin) + Math.Min(0, font * cos);
                overlays[i] = overlay with
                {
                    FontSize = font,
                    X = chartRect.Left + box.Center.X - fittedRotatedWidth / 2 - fittedMinX,
                    Y = chartRect.Top + box.Center.Y - fittedRotatedHeight / 2 - fittedMinY
                };
                continue;
            }
            if (!ChartManualLayoutGeometry.TryResolveOrigin(manual, chartRect.Width, chartRect.Height, automatic, out var origin))
                continue;
            var bounds = ChartManualLayoutGeometry.ClampInside(
                new LayoutRect(origin.X, origin.Y, rotatedWidth, rotatedHeight), chartRect.Width, chartRect.Height);
            overlays[i] = overlay with { X = chartRect.Left + bounds.Left - minX, Y = chartRect.Top + bounds.Top - minY };
        }
    }

    private static void AddRotatedAxisOverlay(
        ICollection<PrintChartTextOverlayPlan> overlays, string? text, LayoutRect rect, double inset,
        double fontSize, PresentationRgb color, double rotation, bool horizontal,
        PrintChartTextOverlayRole role, PrintChartTextMeasure measureText, bool right = false)
    {
        var bounded = BoundOverlayText(text, (horizontal ? rect.Width : rect.Height) - 2 * inset, fontSize, measureText);
        if (bounded.Length == 0)
            return;

        var width = measureText(bounded, fontSize).WidthIncludingTrailingWhitespace;
        var height = fontSize;
        var (rotatedWidth, rotatedHeight) = ChartAxisTitleStyle.RotatedSize(width, height, rotation);
        var centerX = horizontal ? rect.Center.X : right ? rect.Right - inset - rotatedWidth / 2 : rect.Left + inset + rotatedWidth / 2;
        var centerY = horizontal ? rect.Bottom - inset - rotatedHeight / 2 : rect.Center.Y;
        var radians = rotation * Math.PI / 180;
        var anchorX = centerX - (Math.Cos(radians) * width - Math.Sin(radians) * height) / 2;
        var anchorY = centerY - (Math.Sin(radians) * width + Math.Cos(radians) * height) / 2;
        overlays.Add(CreateOverlay(bounded, anchorX, anchorY, fontSize, color, rotation, role));
    }

    private static void AddNonTitleOverlays(
        ICollection<PrintChartTextOverlayPlan> overlays,
        ChartModel chart,
        WorkbookTheme workbookTheme,
        LayoutRect chartRect,
        IReadOnlyList<ChartDataCell>? chartDataCells,
        IReadOnlyDictionary<(uint Row, uint Col), DisplayCell> pageCellLookup,
        PrintChartTextMeasure measureText,
        Sheet? dataSheet,
        IReadOnlyDictionary<int, ChartSeriesValueData>? liveSeries,
        Func<int, string?>? liveNames)
    {
        if (IsPieFamily(chart.Type))
        {
            AddPieFamilyTextOverlays(overlays, chart, workbookTheme, chartRect, chartDataCells, pageCellLookup, measureText, dataSheet, liveSeries, liveNames);
            return;
        }

        if (!SupportsNonTitleTextOverlays(chart.Type))
            return;

        var cellLookup = BuildCellLookup(chart, chartDataCells, pageCellLookup, dataSheet);
        var categories = ResolvePrintCategories(chart, cellLookup, liveSeries);
        var series = ResolvePrintSeries(chart, cellLookup, categories, liveSeries, liveNames);
        if (series.Count == 0)
            return;

        var plotRect = EstimatePlotRect(chart, chartRect);
        var valueRange = GetValueRange(chart, series);
        AddLegendEntryOverlays(overlays, chart, workbookTheme, chartRect, series, measureText);
        AddCategoryTickLabelOverlays(overlays, chart, workbookTheme, chartRect, plotRect, categories, measureText);
        if (valueRange is { } range)
        {
            AddValueAxisTickLabelOverlays(overlays, chart, workbookTheme, chartRect, plotRect, range, measureText);
            AddDataLabelOverlays(overlays, chart, workbookTheme, plotRect, range, series, measureText);
        }
    }

    private static bool SupportsNonTitleTextOverlays(ChartType chartType) =>
        chartType is ChartType.Column
            or ChartType.ThreeDColumn
            or ChartType.StackedColumn
            or ChartType.PercentStackedColumn
            or ChartType.Line
            or ChartType.ThreeDLine
            or ChartType.Area
            or ChartType.ThreeDArea
            or ChartType.Bar
            or ChartType.ThreeDBar
            or ChartType.StackedBar
            or ChartType.PercentStackedBar;

    private static bool IsPieFamily(ChartType chartType) =>
        ChartTypeSupport.IsPieFamily(chartType);

    private static void AddPieFamilyTextOverlays(
        ICollection<PrintChartTextOverlayPlan> overlays,
        ChartModel chart,
        WorkbookTheme workbookTheme,
        LayoutRect chartRect,
        IReadOnlyList<ChartDataCell>? chartDataCells,
        IReadOnlyDictionary<(uint Row, uint Col), DisplayCell> pageCellLookup,
        PrintChartTextMeasure measureText,
        Sheet? dataSheet,
        IReadOnlyDictionary<int, ChartSeriesValueData>? liveSeries,
        Func<int, string?>? liveNames)
    {
        var cellLookup = BuildCellLookup(chart, chartDataCells, pageCellLookup, dataSheet);
        var categories = ResolvePrintCategories(chart, cellLookup, liveSeries);
        var series = ResolvePrintSeries(chart, cellLookup, categories, liveSeries, liveNames);
        if (series.Count == 0)
            return;

        var plotRect = EstimatePlotRect(chart, chartRect);
        // Pie legends describe categories, including for multi-ring doughnuts.
        var legendSeries = chart.Type == ChartType.Doughnut
            ? series.FirstOrDefault(item => item.Points.Count > 0)
            : series[0];
        var legendEntries = (legendSeries.Points ?? [])
            .Select(point => new PrintedChartSeries(point.Category, point.Index, [point]))
            .ToList();
        AddLegendEntryOverlays(overlays, chart, workbookTheme, chartRect, legendEntries, measureText);
        // Pie and 3D pie display the first series. Doughnuts display each series as a ring.
        var ringCount = chart.Type == ChartType.Doughnut ? series.Count : 1;
        var labelCount = 0;
        for (var ringIndex = 0; ringIndex < ringCount; ringIndex++)
            AddPieDataLabelOverlays(overlays, chart, workbookTheme, plotRect, chartRect,
                series[ringIndex], ringIndex, ringCount, ref labelCount, measureText);
    }

    /// <summary>
    /// Seeds the overlay lookup from the printed page's own cells, then overlays the viewport's
    /// authoritative <see cref="ChartDataCell"/> values on top.
    ///
    /// <paramref name="pageCellLookup"/> is built for the PAGE, not for the chart, so it carries real
    /// values for cells the chart itself must not read: the printed page's hidden merge-anchor rows
    /// (<c>ViewportService.BuildRowMetrics</c> deliberately keeps those in <c>ViewportModel.Cells</c>,
    /// the WPF <c>PrintRenderer</c> seed) and -- in the portable page-model path -- every cell of the
    /// chart's DataRange, hidden or not (<c>PageContentRenderModelBuilder.BuildChartCellLookup</c>).
    /// <paramref name="chartDataCells"/> is a de-duplicated union over visible charts. It omits hidden
    /// cells for charts that suppress them, but a permissive sibling can add those same cells back to
    /// the union. Apply the current chart's own hidden-row/column rule both to the page seed and to every
    /// union entry so labels, ticks, and legends cannot inherit a sibling chart's setting.
    /// </summary>
    private static Dictionary<(uint Row, uint Col), DisplayCell> BuildCellLookup(
        ChartModel chart,
        IReadOnlyList<ChartDataCell>? chartDataCells,
        IReadOnlyDictionary<(uint Row, uint Col), DisplayCell> pageCellLookup,
        Sheet? dataSheet)
    {
        var sheetId = chart.DataRange.Start.Sheet;
        Dictionary<(uint Row, uint Col), DisplayCell> lookup;
        if (!chart.ShowDataInHiddenRowsAndColumns && dataSheet is not null && dataSheet.Id == sheetId)
        {
            lookup = new Dictionary<(uint Row, uint Col), DisplayCell>(pageCellLookup.Count);
            foreach (var entry in pageCellLookup)
            {
                if (dataSheet.IsRowEffectivelyHidden(entry.Key.Row) || dataSheet.IsColEffectivelyHidden(entry.Key.Col))
                    continue;

                lookup[entry.Key] = entry.Value;
            }
        }
        else
        {
            lookup = new Dictionary<(uint Row, uint Col), DisplayCell>(pageCellLookup);
        }

        if (chartDataCells is not { Count: > 0 })
            return lookup;

        foreach (var cell in chartDataCells)
        {
            if (cell.SheetId != sheetId)
                continue;

            if (!chart.ShowDataInHiddenRowsAndColumns &&
                dataSheet is not null && dataSheet.Id == sheetId &&
                (dataSheet.IsRowEffectivelyHidden(cell.Row) || dataSheet.IsColEffectivelyHidden(cell.Col)))
            {
                continue;
            }

            lookup[(cell.Row, cell.Col)] = new DisplayCell(
                cell.Row,
                cell.Col,
                cell.RawValue,
                cell.DisplayText,
                null,
                StyleId.Default,
                null);
        }

        return lookup;
    }

    private static IReadOnlyList<string> ResolvePrintCategories(
        ChartModel chart, IReadOnlyDictionary<(uint Row, uint Col), DisplayCell> lookup,
        IReadOnlyDictionary<int, ChartSeriesValueData>? liveSeries)
    {
        var live = liveSeries?.Values.FirstOrDefault(value => value.SourceVisible && value.Categories is { Count: > 0 });
        if (live?.Categories is not { } categories)
        {
            if (chart.EmbeddedSeriesData is { Count: > 0 } cached &&
                !ChartLayoutRequestBuilder.CanDataRangeRepresentEmbeddedSeries(chart, cached))
                return cached.OrderByDescending(series => series.Categories.Count).First().Categories;
            return BuildCategories(chart, lookup);
        }
        return live.VisiblePointIndexes is { } visible
            ? visible.Where(index => index < categories.Count).Select(index => categories[index]).ToArray()
            : categories;
    }

    private static IReadOnlyList<PrintedChartSeries> ResolvePrintSeries(
        ChartModel chart, IReadOnlyDictionary<(uint Row, uint Col), DisplayCell> lookup,
        IReadOnlyList<string> categories, IReadOnlyDictionary<int, ChartSeriesValueData>? liveSeries,
        Func<int, string?>? liveNames)
    {
        var stored = BuildSeries(chart, lookup, categories).ToDictionary(series => series.Index);
        if (chart.EmbeddedSeriesData is { Count: > 0 } cached &&
            (!ChartLayoutRequestBuilder.CanDataRangeRepresentEmbeddedSeries(chart, cached) || stored.Count == 0))
        {
            stored.Clear();
            foreach (var item in cached)
            {
                var points = item.Values.Select((value, index) => (value, index))
                    .Where(point => point.value is { } value && double.IsFinite(value))
                    .Select(point => new PrintedChartPoint(
                        point.index < item.Categories.Count ? item.Categories[point.index]
                            : (point.index + 1).ToString(CultureInfo.InvariantCulture),
                        point.index, point.value!.Value)).ToArray();
                if (points.Length > 0 || IsPieFamily(chart.Type))
                    stored[item.SeriesIndex] = new PrintedChartSeries(item.SeriesName ?? $"Series {item.SeriesIndex + 1}", item.SeriesIndex, points);
            }
        }
        if (liveSeries is not null)
        {
            foreach (var (index, live) in liveSeries)
            {
                if (!live.SourceVisible)
                {
                    stored.Remove(index);
                    continue;
                }
                if (live.Values is not { } values)
                    continue;

                var visible = live.VisiblePointIndexes?.ToHashSet();
                var points = new List<PrintedChartPoint>();
                var plotIndex = 0;
                for (var point = 0; point < values.Count; point++)
                {
                    if (visible is not null && !visible.Contains(point))
                        continue;
                    var currentIndex = plotIndex++;
                    if (values[point] is not { } value || !double.IsFinite(value))
                        continue;
                    var labels = live.Categories;
                    var label = labels is not null && point < labels.Count ? labels[point]
                        : currentIndex < categories.Count ? categories[currentIndex]
                        : (currentIndex + 1).ToString(CultureInfo.InvariantCulture);
                    points.Add(new PrintedChartPoint(label, currentIndex, value));
                }
                var name = liveNames?.Invoke(index) ?? live.Name ??
                    (stored.TryGetValue(index, out var previous) ? previous.Name : $"Series {index + 1}");
                if (points.Count == 0 && !IsPieFamily(chart.Type))
                    stored.Remove(index);
                else
                    stored[index] = new PrintedChartSeries(name, index, points);
            }
        }
        return stored.Values.OrderBy(series => series.Index)
            .Select(series => liveNames?.Invoke(series.Index) is { Length: > 0 } name
                ? series with { Name = name } : series).ToArray();
    }

    private static IReadOnlyList<string> BuildCategories(
        ChartModel chart,
        IReadOnlyDictionary<(uint Row, uint Col), DisplayCell> cellLookup)
    {
        var dataStartRow = GetDataStartRow(chart);
        var endRow = GetLogicalEndRow(chart);
        if (dataStartRow > endRow)
            return [];

        var categories = new List<string>();
        for (var row = dataStartRow; row <= endRow; row++)
        {
            var fallback = (categories.Count + 1).ToString(CultureInfo.InvariantCulture);
            if (!chart.FirstColIsCategories ||
                !TryGetLogicalCell(chart, cellLookup, row, chart.DataRange.Start.Col, out var cell) ||
                string.IsNullOrWhiteSpace(cell.DisplayText))
            {
                categories.Add(fallback);
                continue;
            }

            categories.Add(cell.DisplayText.Trim());
        }

        return categories;
    }

    private static IReadOnlyList<PrintedChartSeries> BuildSeries(
        ChartModel chart,
        IReadOnlyDictionary<(uint Row, uint Col), DisplayCell> cellLookup,
        IReadOnlyList<string> categories)
    {
        var dataStartRow = GetDataStartRow(chart);
        var endRow = GetLogicalEndRow(chart);
        if (dataStartRow > endRow)
            return [];

        var seriesList = new List<PrintedChartSeries>();
        var columns = GetOverlayValueColumns(chart);
        var seriesColumns = chart.SeriesInRows || columns.Count == 0
            ? columns.Select((column, index) => new ChartSeriesColumn(index, column)).ToArray()
            : ChartSeriesColumnPolicy.GetCurrentSeriesColumns(chart, columns[0], columns[^1]);
        foreach (var mapping in seriesColumns)
        {
            var column = mapping.Column;
            var seriesIndex = mapping.SeriesIndex;
            var points = new List<PrintedChartPoint>();
            var pointIndex = 0;
            for (var row = dataStartRow; row <= endRow; row++, pointIndex++)
            {
                if (!TryGetLogicalCell(chart, cellLookup, row, column, out var cell) ||
                    !TryGetNumericValue(cell, out var value))
                {
                    continue;
                }

                var category = pointIndex < categories.Count
                    ? categories[pointIndex]
                    : (pointIndex + 1).ToString(CultureInfo.InvariantCulture);
                points.Add(new PrintedChartPoint(category, pointIndex, value));
            }

            // Empty pie-family series still occupy their original ring (or first-series slot).
            if (points.Count == 0 && !IsPieFamily(chart.Type))
                continue;

            seriesList.Add(new PrintedChartSeries(
                GetSeriesName(chart, cellLookup, column, seriesIndex),
                seriesIndex,
                points));
        }

        return seriesList;
    }

    private static string GetSeriesName(
        ChartModel chart,
        IReadOnlyDictionary<(uint Row, uint Col), DisplayCell> cellLookup,
        uint column,
        int seriesIndex)
    {
        if (chart.FirstRowIsHeader &&
            TryGetLogicalCell(chart, cellLookup, chart.DataRange.Start.Row, column, out var header) &&
            !string.IsNullOrWhiteSpace(header.DisplayText))
        {
            return header.DisplayText.Trim();
        }

        return string.Create(CultureInfo.InvariantCulture, $"Series {seriesIndex + 1}");
    }

    private static uint GetDataStartRow(ChartModel chart) =>
        chart.FirstRowIsHeader ? chart.DataRange.Start.Row + 1 : chart.DataRange.Start.Row;

    private static uint GetLogicalEndRow(ChartModel chart) =>
        chart.SeriesInRows
            ? chart.DataRange.Start.Row + (chart.DataRange.End.Col - chart.DataRange.Start.Col)
            : chart.DataRange.End.Row;

    private static IReadOnlyList<uint> GetOverlayValueColumns(ChartModel chart)
    {
        if (!chart.SeriesInRows)
            return ChartTypeSupport.GetYAxisValueColumns(chart);

        var startColumn = chart.DataRange.Start.Col + (chart.FirstColIsCategories ? 1u : 0u);
        if (startColumn > chart.DataRange.Start.Col + (chart.DataRange.End.Row - chart.DataRange.Start.Row))
            return [];

        var endColumn = chart.DataRange.Start.Col + (chart.DataRange.End.Row - chart.DataRange.Start.Row);
        var columns = new List<uint>();
        for (var column = startColumn; column <= endColumn; column++)
            columns.Add(column);
        return columns;
    }

    private static bool TryGetLogicalCell(
        ChartModel chart,
        IReadOnlyDictionary<(uint Row, uint Col), DisplayCell> cellLookup,
        uint row,
        uint column,
        out DisplayCell cell)
    {
        var address = chart.SeriesInRows
            ? ChartRenderPolicyPlanner.TransposeCoordinate(
                row,
                column,
                chart.DataRange.Start.Row,
                chart.DataRange.Start.Col)
            : (row, column);
        return cellLookup.TryGetValue(address, out cell);
    }

    private static bool TryGetNumericValue(DisplayCell cell, out double value)
    {
        switch (cell.RawValue)
        {
            case NumberValue number:
                value = number.Value;
                return double.IsFinite(value);
            case DateTimeValue dateTime:
                value = dateTime.Value;
                return double.IsFinite(value);
            case BoolValue boolean:
                value = boolean.Value ? 1 : 0;
                return true;
        }

        return double.TryParse(cell.DisplayText, NumberStyles.Any, CultureInfo.InvariantCulture, out value) &&
               double.IsFinite(value);
    }

    private static LayoutRect EstimatePlotRect(ChartModel chart, LayoutRect chartRect)
    {
        var leftReserve = Math.Max(34, chartRect.Width * 0.14);
        var rightReserve = chart.ShowLegend && chart.LegendPosition == ChartLegendPosition.Right
            ? Math.Max(76, chartRect.Width * 0.25)
            : Math.Max(14, chartRect.Width * 0.05);
        var topReserve = string.IsNullOrWhiteSpace(chart.Title)
            ? Math.Max(12, chartRect.Height * 0.06)
            : Math.Max(28, chartRect.Height * 0.14);
        var bottomReserve = Math.Max(30, chartRect.Height * 0.17);

        if (chart.LegendPosition == ChartLegendPosition.Left && chart.ShowLegend)
            leftReserve = Math.Max(leftReserve, Math.Max(76, chartRect.Width * 0.25));
        if (chart.LegendPosition == ChartLegendPosition.Top && chart.ShowLegend)
            topReserve = Math.Max(topReserve, Math.Max(32, chartRect.Height * 0.16));
        if (chart.LegendPosition == ChartLegendPosition.Bottom && chart.ShowLegend)
            bottomReserve = Math.Max(bottomReserve, Math.Max(42, chartRect.Height * 0.22));

        var width = Math.Max(1, chartRect.Width - leftReserve - rightReserve);
        var height = Math.Max(1, chartRect.Height - topReserve - bottomReserve);
        return new LayoutRect(chartRect.Left + leftReserve, chartRect.Top + topReserve, width, height);
    }

    private static PrintedChartValueRange? GetValueRange(
        ChartModel chart,
        IReadOnlyList<PrintedChartSeries> series)
    {
        var allValues = series.SelectMany(item => item.Points).Select(point => point.Value).ToList();
        if (allValues.Count == 0)
            return null;

        var isHorizontalValueAxis = IsHorizontalBar(chart.Type);
        var axisMinimum = isHorizontalValueAxis ? chart.XAxisMinimum : chart.YAxisMinimum;
        var axisMaximum = isHorizontalValueAxis ? chart.XAxisMaximum : chart.YAxisMaximum;
        var minimum = axisMinimum is { } explicitMinimum && double.IsFinite(explicitMinimum)
            ? explicitMinimum
            : Math.Min(0, allValues.Min());
        var maximum = axisMaximum is { } explicitMaximum && double.IsFinite(explicitMaximum)
            ? explicitMaximum
            : Math.Max(0, allValues.Max());

        if (!double.IsFinite(minimum) || !double.IsFinite(maximum))
            return null;
        if (maximum < minimum)
            (minimum, maximum) = (maximum, minimum);
        if (Math.Abs(maximum - minimum) < 0.000001)
        {
            maximum += 1;
            minimum -= 1;
        }

        return new PrintedChartValueRange(minimum, maximum);
    }

    private static void AddLegendEntryOverlays(
        ICollection<PrintChartTextOverlayPlan> overlays,
        ChartModel chart,
        WorkbookTheme workbookTheme,
        LayoutRect chartRect,
        IReadOnlyList<PrintedChartSeries> series,
        PrintChartTextMeasure measureText)
    {
        if (!chart.ShowLegend || chart.LegendPosition == ChartLegendPosition.None)
            return;

        var legendEntries = series
            .Where(item => !IsLegendEntryDeleted(chart, item.Index))
            .Where(item => !string.IsNullOrWhiteSpace(item.Name))
            .Take(MaxLegendEntries)
            .ToList();
        if (legendEntries.Count == 0)
            return;

        var fontSize = legendEntries.Max(entry => ChartLegendTextStyle.FontSize(chart, ChartLegendTextStyle.Entry(chart, entry.Index)));
        var lineHeight = Math.Max(fontSize + 2, fontSize * 1.25);
        var inset = Math.Min(8, Math.Max(3, chartRect.Width / 40));
        if (chart.LegendPosition is ChartLegendPosition.Top or ChartLegendPosition.Bottom)
        {
            var maxItemWidth = Math.Max(28, (chartRect.Width - inset * 2) / legendEntries.Count);
            var y = chart.LegendPosition == ChartLegendPosition.Top
                ? chartRect.Top + Math.Max(fontSize + 6, chartRect.Height * 0.12)
                : chartRect.Bottom - lineHeight - inset;
            for (var i = 0; i < legendEntries.Count; i++)
            {
                var entry = legendEntries[i];
                var format = ChartLegendTextStyle.Entry(chart, entry.Index);
                var entrySize = ChartLegendTextStyle.FontSize(chart, format);
                var color = ToPresentationColor(ChartLegendTextStyle.Color(chart, workbookTheme, format) ?? ResolveDefaultOverlayColor(chart, workbookTheme));
                var bounded = BoundOverlayText(entry.Name, maxItemWidth - 4, entrySize, measureText);
                if (bounded.Length == 0)
                    continue;

                overlays.Add(CreateOverlay(
                    bounded,
                    chartRect.Left + inset + i * maxItemWidth,
                    y,
                    entrySize,
                    color,
                    rotationDegrees: 0,
                    role: PrintChartTextOverlayRole.LegendEntry) with
                { Bold = ChartLegendTextStyle.Bold(chart, format), Italic = ChartLegendTextStyle.Italic(chart, format) });
            }

            return;
        }

        var legendWidth = Math.Min(Math.Max(70, chartRect.Width * 0.24), Math.Max(70, chartRect.Width - inset * 2));
        var x = chart.LegendPosition == ChartLegendPosition.Left
            ? chartRect.Left + inset
            : chartRect.Right - legendWidth - inset;
        var yStart = chartRect.Top + Math.Max(30, chartRect.Height * 0.24);
        for (var i = 0; i < legendEntries.Count; i++)
        {
            var entry = legendEntries[i];
            var format = ChartLegendTextStyle.Entry(chart, entry.Index);
            var entrySize = ChartLegendTextStyle.FontSize(chart, format);
            var color = ToPresentationColor(ChartLegendTextStyle.Color(chart, workbookTheme, format) ?? ResolveDefaultOverlayColor(chart, workbookTheme));
            var bounded = BoundOverlayText(entry.Name, legendWidth, entrySize, measureText);
            if (bounded.Length == 0)
                continue;

            overlays.Add(CreateOverlay(
                bounded,
                x,
                yStart + i * lineHeight,
                entrySize,
                color,
                rotationDegrees: 0,
                role: PrintChartTextOverlayRole.LegendEntry) with
            { Bold = ChartLegendTextStyle.Bold(chart, format), Italic = ChartLegendTextStyle.Italic(chart, format) });
        }
    }

    private static bool IsLegendEntryDeleted(ChartModel chart, int index)
    {
        return ChartLegendTextStyle.Entry(chart, index)?.IsDeleted == true;
    }

    private static void AddValueAxisTickLabelOverlays(
        ICollection<PrintChartTextOverlayPlan> overlays,
        ChartModel chart,
        WorkbookTheme workbookTheme,
        LayoutRect chartRect,
        LayoutRect plotRect,
        PrintedChartValueRange valueRange,
        PrintChartTextMeasure measureText)
    {
        if (IsHorizontalBar(chart.Type))
            AddHorizontalValueAxisTickLabelOverlays(overlays, chart, workbookTheme, plotRect, valueRange, measureText);
        else
            AddVerticalValueAxisTickLabelOverlays(overlays, chart, workbookTheme, chartRect, plotRect, valueRange, measureText);
    }

    private static void AddVerticalValueAxisTickLabelOverlays(
        ICollection<PrintChartTextOverlayPlan> overlays,
        ChartModel chart,
        WorkbookTheme workbookTheme,
        LayoutRect chartRect,
        LayoutRect plotRect,
        PrintedChartValueRange valueRange,
        PrintChartTextMeasure measureText)
    {
        if (chart.HideYAxis || !chart.ShowYAxisLabels || chart.YAxisLogScale)
            return;

        var fontSize = NormalizeFontSize(chart.YAxisLabelFontSize, chart.ChartDefaultFontSize);
        var color = ResolveYAxisLabelOverlayColor(chart, workbookTheme);
        var maxWidth = Math.Max(1, plotRect.Left - chartRect.Left - 8);
        foreach (var tick in BuildValueTicks(chart, valueRange, useHorizontalAxis: false))
        {
            var text = ChartDataLabelTextPlanner.FormatAxisValue(chart.YAxisNumberFormat, tick);
            var bounded = BoundOverlayText(text, maxWidth, fontSize, measureText);
            if (bounded.Length == 0)
                continue;

            var textWidth = measureText(bounded, fontSize).WidthIncludingTrailingWhitespace;
            var normalized = NormalizeValue(tick, valueRange.Minimum, valueRange.Maximum);
            if (chart.YAxisReverseOrder)
                normalized = 1 - normalized;

            overlays.Add(CreateOverlay(
                bounded,
                plotRect.Left - textWidth - 4,
                plotRect.Bottom - normalized * plotRect.Height - fontSize / 2,
                fontSize,
                color,
                chart.YAxisLabelAngle,
                PrintChartTextOverlayRole.ValueTickLabel));
        }
    }

    private static void AddHorizontalValueAxisTickLabelOverlays(
        ICollection<PrintChartTextOverlayPlan> overlays,
        ChartModel chart,
        WorkbookTheme workbookTheme,
        LayoutRect plotRect,
        PrintedChartValueRange valueRange,
        PrintChartTextMeasure measureText)
    {
        if (chart.HideXAxis || !chart.ShowXAxisLabels || chart.XAxisLogScale)
            return;

        var ticks = BuildValueTicks(chart, valueRange, useHorizontalAxis: true);
        if (ticks.Count == 0)
            return;

        var fontSize = NormalizeFontSize(chart.XAxisLabelFontSize, chart.ChartDefaultFontSize);
        var color = ResolveXAxisLabelOverlayColor(chart, workbookTheme);
        var slotWidth = Math.Max(1, plotRect.Width / ticks.Count);
        foreach (var tick in ticks)
        {
            var normalized = NormalizeValue(tick, valueRange.Minimum, valueRange.Maximum);
            if (chart.XAxisReverseOrder)
                normalized = 1 - normalized;

            AddCenteredOverlay(
                overlays,
                ChartDataLabelTextPlanner.FormatAxisValue(chart.XAxisNumberFormat, tick),
                plotRect.Left + normalized * plotRect.Width,
                plotRect.Bottom + 3,
                slotWidth,
                fontSize,
                color,
                chart.XAxisLabelAngle,
                PrintChartTextOverlayRole.ValueTickLabel,
                measureText);
        }
    }

    private static IReadOnlyList<double> BuildValueTicks(
        ChartModel chart,
        PrintedChartValueRange valueRange,
        bool useHorizontalAxis)
    {
        var majorUnit = useHorizontalAxis ? chart.XAxisMajorUnit : chart.YAxisMajorUnit;
        if (majorUnit is { } explicitMajorUnit &&
            double.IsFinite(explicitMajorUnit) &&
            explicitMajorUnit > 0.000001)
        {
            var ticks = new List<double>();
            for (var value = valueRange.Minimum;
                 value <= valueRange.Maximum + 0.000001 && ticks.Count < MaxValueAxisTickLabels;
                 value += explicitMajorUnit)
            {
                ticks.Add(NormalizeAxisZero(value));
            }

            if (ticks.Count == 0 ||
                (Math.Abs(ticks[^1] - valueRange.Maximum) > 0.000001 &&
                 ticks.Count < MaxValueAxisTickLabels))
            {
                ticks.Add(NormalizeAxisZero(valueRange.Maximum));
            }

            return ticks;
        }

        var intervalCount = Math.Min(MaxValueAxisTickLabels - 1, 4);
        var step = (valueRange.Maximum - valueRange.Minimum) / intervalCount;
        var automaticTicks = new List<double>(intervalCount + 1);
        for (var i = 0; i <= intervalCount; i++)
            automaticTicks.Add(NormalizeAxisZero(valueRange.Minimum + step * i));
        return automaticTicks;
    }

    private static double NormalizeAxisZero(double value) =>
        Math.Abs(value) < 0.000001 ? 0 : value;

    private static void AddCategoryTickLabelOverlays(
        ICollection<PrintChartTextOverlayPlan> overlays,
        ChartModel chart,
        WorkbookTheme workbookTheme,
        LayoutRect chartRect,
        LayoutRect plotRect,
        IReadOnlyList<string> categories,
        PrintChartTextMeasure measureText)
    {
        if (categories.Count == 0)
            return;

        if (IsHorizontalBar(chart.Type))
            AddBarCategoryTickLabelOverlays(overlays, chart, workbookTheme, chartRect, plotRect, categories, measureText);
        else
            AddBottomCategoryTickLabelOverlays(overlays, chart, workbookTheme, plotRect, categories, measureText);
    }

    private static void AddBottomCategoryTickLabelOverlays(
        ICollection<PrintChartTextOverlayPlan> overlays,
        ChartModel chart,
        WorkbookTheme workbookTheme,
        LayoutRect plotRect,
        IReadOnlyList<string> categories,
        PrintChartTextMeasure measureText)
    {
        if (!chart.ShowXAxisLabels)
            return;

        var fontSize = NormalizeFontSize(chart.XAxisLabelFontSize, chart.ChartDefaultFontSize);
        var color = ResolveXAxisLabelOverlayColor(chart, workbookTheme);
        var maxLabels = Math.Max(1, (int)Math.Floor(plotRect.Width / 42));
        var skip = Math.Max(1, (int)Math.Ceiling(categories.Count / (double)maxLabels));
        var slotWidth = Math.Max(1, plotRect.Width / categories.Count * skip);
        for (var i = 0; i < categories.Count; i += skip)
        {
            AddCenteredOverlay(
                overlays,
                categories[i],
                plotRect.Left + (i + 0.5) * plotRect.Width / categories.Count,
                plotRect.Bottom + 3,
                slotWidth,
                fontSize,
                color,
                chart.XAxisLabelAngle,
                PrintChartTextOverlayRole.CategoryTickLabel,
                measureText);
        }
    }

    private static void AddBarCategoryTickLabelOverlays(
        ICollection<PrintChartTextOverlayPlan> overlays,
        ChartModel chart,
        WorkbookTheme workbookTheme,
        LayoutRect chartRect,
        LayoutRect plotRect,
        IReadOnlyList<string> categories,
        PrintChartTextMeasure measureText)
    {
        if (!chart.ShowYAxisLabels)
            return;

        var fontSize = NormalizeFontSize(chart.YAxisLabelFontSize, chart.ChartDefaultFontSize);
        var color = ResolveYAxisLabelOverlayColor(chart, workbookTheme);
        var maxLabels = Math.Max(1, (int)Math.Floor(plotRect.Height / Math.Max(12, fontSize * 1.5)));
        var skip = Math.Max(1, (int)Math.Ceiling(categories.Count / (double)maxLabels));
        var maxWidth = Math.Max(1, plotRect.Left - chartRect.Left - 8);
        for (var i = 0; i < categories.Count; i += skip)
        {
            var bounded = BoundOverlayText(categories[i], maxWidth, fontSize, measureText);
            if (bounded.Length == 0)
                continue;

            var textWidth = measureText(bounded, fontSize).WidthIncludingTrailingWhitespace;
            overlays.Add(CreateOverlay(
                bounded,
                plotRect.Left - textWidth - 4,
                plotRect.Top + (i + 0.5) * plotRect.Height / categories.Count - fontSize / 2,
                fontSize,
                color,
                chart.YAxisLabelAngle,
                PrintChartTextOverlayRole.CategoryTickLabel));
        }
    }

    private static void AddDataLabelOverlays(
        ICollection<PrintChartTextOverlayPlan> overlays,
        ChartModel chart,
        WorkbookTheme workbookTheme,
        LayoutRect plotRect,
        PrintedChartValueRange valueRange,
        IReadOnlyList<PrintedChartSeries> series,
        PrintChartTextMeasure measureText)
    {
        var pointCount = Math.Max(1, series.Max(item => item.Points.Count == 0 ? 0 : item.Points.Max(point => point.Index) + 1));
        var seriesCount = Math.Max(1, series.Count);
        var labelCount = 0;
        foreach (var item in series)
        {
            var offset = (item.Index - (seriesCount - 1) / 2.0) * Math.Min(10, plotRect.Width / Math.Max(1, pointCount * seriesCount + 1));
            foreach (var point in item.Points)
            {
                var (seriesFormat, pointFormat) = GetDataLabelFormats(chart, item.Index, point.Index);
                var rangeLabel = chart.RangeDataLabels.FirstOrDefault(label => label.SeriesIndex == item.Index && label.PointIndex == point.Index);
                if (!ShouldPrintLabel(chart, item.Index, point.Index, rangeLabel, seriesFormat, pointFormat))
                    continue;
                if (labelCount++ >= MaxDataLabelOverlays)
                    return;

                var fontSize = ChartDataLabelTextPlanner.ResolveFontSize(chart, item.Index, point.Index);
                var color = ResolveDataLabelOverlayColor(chart, workbookTheme, seriesFormat, pointFormat);
                var text = rangeLabel?.Text ?? ChartDataLabelTextPlanner.FormatDataLabel(chart, item.Name, point.Category, point.Value, seriesFormat, pointFormat);
                var bounded = BoundOverlayText(text, 86, fontSize, measureText);
                if (bounded.Length == 0)
                    continue;

                var (x, y) = IsHorizontalBar(chart.Type)
                    ? GetHorizontalDataLabelPoint(plotRect, point, pointCount, valueRange.Minimum, valueRange.Maximum, fontSize)
                    : GetVerticalDataLabelPoint(plotRect, point, pointCount, valueRange.Minimum, valueRange.Maximum, fontSize, offset);
                if (!double.IsFinite(x) || !double.IsFinite(y))
                    continue;

                overlays.Add(CreateOverlay(
                    bounded,
                    Math.Clamp(x, plotRect.Left, Math.Max(plotRect.Left, plotRect.Right - 4)),
                    Math.Clamp(y, plotRect.Top, Math.Max(plotRect.Top, plotRect.Bottom - fontSize)),
                    fontSize,
                    color,
                    chart.DataLabelAngle,
                    PrintChartTextOverlayRole.DataLabel));
            }
        }
    }

    private static void AddPieDataLabelOverlays(
        ICollection<PrintChartTextOverlayPlan> overlays,
        ChartModel chart,
        WorkbookTheme workbookTheme,
        LayoutRect plotRect,
        LayoutRect chartRect,
        PrintedChartSeries pieSeries,
        int ringIndex,
        int ringCount,
        ref int labelCount,
        PrintChartTextMeasure measureText)
    {
        var total = 0d;
        foreach (var point in pieSeries.Points)
            total += Math.Max(0, point.Value);
        if (total <= 0)
            return;

        var accumulatedAngle = chart.ResolveFirstSliceAngle();
        foreach (var point in pieSeries.Points)
        {
            var positiveValue = Math.Max(0, point.Value);
            var sweep = positiveValue / total * 360.0;
            var midAngle = accumulatedAngle + sweep / 2.0;
            accumulatedAngle += sweep;

            var (seriesFormat, pointFormat) = GetDataLabelFormats(chart, pieSeries.Index, point.Index);
            var rangeLabel = chart.RangeDataLabels.FirstOrDefault(label => label.SeriesIndex == pieSeries.Index && label.PointIndex == point.Index);
            if (!ShouldPrintLabel(chart, pieSeries.Index, point.Index, rangeLabel, seriesFormat, pointFormat))
                continue;
            if (labelCount++ >= MaxDataLabelOverlays)
                return;

            var fontSize = ChartDataLabelTextPlanner.ResolveFontSize(chart, pieSeries.Index, point.Index);
            var color = ResolveDataLabelOverlayColor(chart, workbookTheme, seriesFormat, pointFormat);
            var text = rangeLabel?.Text ?? ChartDataLabelTextPlanner.FormatPieDataLabel(
                chart, pieSeries.Name, point.Category, point.Value, positiveValue / total, seriesFormat, pointFormat);
            if (string.IsNullOrWhiteSpace(text))
                continue;

            var (anchor, side) = GetPieDataLabelAnchor(chart, plotRect, pieSeries.Index, point.Index,
                midAngle, ringIndex, ringCount);
            var y = Math.Clamp(anchor.Y - fontSize / 2, chartRect.Top, Math.Max(chartRect.Top, chartRect.Bottom - fontSize));
            if (side != 0)
            {
                // Outside labels start after the same leader-line offset used by the chart layout.
                var edgeX = Math.Clamp(anchor.X, chartRect.Left, chartRect.Right);
                var availableWidth = side > 0 ? chartRect.Right - edgeX : edgeX - chartRect.Left;
                if (availableWidth < 1)
                    continue;

                var bounded = BoundOverlayText(text, availableWidth, fontSize, measureText);
                if (bounded.Length == 0)
                    continue;

                var width = measureText(bounded, fontSize).WidthIncludingTrailingWhitespace;
                AddCenteredOverlay(overlays, bounded, edgeX + side * width / 2, y, availableWidth,
                    fontSize, color, chart.DataLabelAngle, PrintChartTextOverlayRole.DataLabel, measureText);
            }
            else
            {
                var centerX = Math.Clamp(anchor.X, chartRect.Left, chartRect.Right);
                // Bound only at the chart edge, where the printed visual itself is clipped.
                var maxWidth = Math.Max(1, 2 * Math.Min(centerX - chartRect.Left, chartRect.Right - centerX));
                AddCenteredOverlay(overlays, text, centerX, y, maxWidth, fontSize, color,
                    chart.DataLabelAngle, PrintChartTextOverlayRole.DataLabel, measureText);
            }
        }
    }

    private static (LayoutPoint Anchor, int Side) GetPieDataLabelAnchor(
        ChartModel chart,
        LayoutRect plotRect,
        int seriesIndex,
        int pointIndex,
        double angleDegrees,
        int ringIndex,
        int ringCount)
    {
        var radius = Math.Min(plotRect.Width, plotRect.Height) / 2;
        var center = plotRect.Center;
        var verticalScale = 1.0;
        if (chart.Type == ChartType.ThreeDPie)
        {
            var projection = ThreeDPieProjection.Fit(plotRect, chart.ThreeDView);
            center = projection.Center;
            radius = projection.Radius;
            verticalScale = projection.VerticalScale;
        }
        if (chart.Type == ChartType.Doughnut)
        {
            var holeRadius = radius * Math.Clamp(chart.DoughnutHoleSize, 0, 0.95);
            radius = holeRadius + (ringIndex + 1) * (radius - holeRadius) / ringCount;
        }
        if (ChartRenderPolicyPlanner.IsPieSliceExploded(chart, seriesIndex, pointIndex) && chart.ExplodedSliceDistance > 0)
        {
            var offset = ChartLayoutEngine.PolarToPixel(center, angleDegrees, radius * chart.ExplodedSliceDistance);
            center = offset with { Y = center.Y + (offset.Y - center.Y) * verticalScale };
        }
        var arc = new LayoutArc(center, radius, 0, angleDegrees, 0) { VerticalScale = verticalScale };

        var position = ChartDataLabelTextPlanner.ResolvePosition(chart, seriesIndex, pointIndex);
        if (position == ChartDataLabelPosition.OutsideEnd)
        {
            // Match the native layout's radial tick, horizontal tick, and label gap.
            var side = Math.Sign(Math.Cos((angleDegrees - 90) * Math.PI / 180));
            var radialEnd = arc.Project(angleDegrees, radius + 6);
            return (new LayoutPoint(radialEnd.X + 12 * side, radialEnd.Y), side);
        }

        var labelRadius = radius * ChartRenderPolicyPlanner.ResolvePieLabelRadiusFraction(position);
        return (arc.Project(angleDegrees, labelRadius), 0);
    }

    private static (double X, double Y) GetVerticalDataLabelPoint(
        LayoutRect plotRect,
        PrintedChartPoint point,
        int pointCount,
        double min,
        double max,
        double fontSize,
        double seriesOffset)
    {
        var x = plotRect.Left + (point.Index + 0.5) * plotRect.Width / pointCount + seriesOffset;
        var y = plotRect.Bottom - NormalizeValue(point.Value, min, max) * plotRect.Height - fontSize - 2;
        return (x, y);
    }

    private static (double X, double Y) GetHorizontalDataLabelPoint(
        LayoutRect plotRect,
        PrintedChartPoint point,
        int pointCount,
        double min,
        double max,
        double fontSize)
    {
        var x = plotRect.Left + NormalizeValue(point.Value, min, max) * plotRect.Width + 3;
        var y = plotRect.Top + (point.Index + 0.5) * plotRect.Height / pointCount - fontSize / 2;
        return (x, y);
    }

    private static void AddCenteredOverlay(
        ICollection<PrintChartTextOverlayPlan> overlays,
        string? text,
        double centerX,
        double y,
        double maxWidth,
        double fontSize,
        PresentationRgb color,
        double rotationDegrees,
        PrintChartTextOverlayRole role,
        PrintChartTextMeasure measureText)
    {
        var bounded = BoundOverlayText(text, maxWidth, fontSize, measureText);
        if (bounded.Length == 0)
            return;

        var textWidth = measureText(bounded, fontSize).WidthIncludingTrailingWhitespace;
        var x = centerX - textWidth / 2;
        overlays.Add(CreateOverlay(bounded, x, y, fontSize, color, rotationDegrees, role));
    }

    private static void AddVerticalAxisOverlay(
        ICollection<PrintChartTextOverlayPlan> overlays,
        string? text,
        double x,
        double centerY,
        double maxWidth,
        double fontSize,
        PresentationRgb color,
        PrintChartTextOverlayRole role,
        PrintChartTextMeasure measureText)
    {
        var bounded = BoundOverlayText(text, maxWidth, fontSize, measureText);
        if (bounded.Length == 0)
            return;

        var textWidth = measureText(bounded, fontSize).WidthIncludingTrailingWhitespace;
        overlays.Add(CreateOverlay(
            bounded,
            x,
            centerY + textWidth / 2 - fontSize,
            fontSize,
            color,
            rotationDegrees: -90,
            role: role));
    }

    private static PrintChartTextOverlayPlan CreateOverlay(
        string text,
        double x,
        double y,
        double fontSize,
        PresentationRgb color,
        double rotationDegrees,
        PrintChartTextOverlayRole role) =>
        new(text, x, y, fontSize, color, rotationDegrees, role);

    public static string BoundOverlayText(
        string? text,
        double maxWidth,
        double fontSize,
        PrintChartTextMeasure measureText)
    {
        ArgumentNullException.ThrowIfNull(measureText);

        if (string.IsNullOrWhiteSpace(text))
            return "";

        var lines = ChartDataLabelTextPlanner.SplitLines(text);
        if (lines.Length > 1)
            return string.Join("\n", lines.Select(line => BoundOverlayText(line, maxWidth, fontSize, measureText)));

        var boundedWidth = Math.Max(1, maxWidth);
        var candidate = text.Trim().TrimEnd();
        if (FitsVisibleWidth(candidate, boundedWidth, fontSize, measureText))
            return candidate;

        while (candidate.Length > 0 && !FitsOverlayWidth(candidate + Ellipsis, boundedWidth, fontSize, measureText))
            candidate = candidate[..^1].TrimEnd();

        return candidate.Length == 0 ? Ellipsis : candidate + Ellipsis;
    }

    private static bool FitsVisibleWidth(
        string text,
        double maxWidth,
        double fontSize,
        PrintChartTextMeasure measureText) =>
        measureText(text, fontSize).Width <= Math.Max(1, maxWidth);

    private static bool FitsOverlayWidth(
        string text,
        double maxWidth,
        double fontSize,
        PrintChartTextMeasure measureText) =>
        measureText(text, fontSize).WidthIncludingTrailingWhitespace <= Math.Max(1, maxWidth);

    private static double NormalizeFontSize(double fontSize, double fallback) =>
        double.IsFinite(fontSize) && fontSize > 0 ? fontSize : fallback;

    private static PresentationRgb ResolveChartTitleOverlayColor(ChartModel chart, WorkbookTheme workbookTheme) =>
        ToPresentationColor(
            chart.ResolveChartTitleTextColor(workbookTheme) ??
            ResolveDefaultOverlayColor(chart, workbookTheme));

    private static PresentationRgb ResolveAxisTitleOverlayColor(ChartModel chart, WorkbookTheme workbookTheme, bool horizontal, bool secondary = false) =>
        ToPresentationColor(
            ChartAxisTitleStyle.Color(chart, workbookTheme, horizontal, secondary) ??
            ResolveDefaultOverlayColor(chart, workbookTheme));

    private static PresentationRgb ResolveXAxisLabelOverlayColor(ChartModel chart, WorkbookTheme workbookTheme) =>
        ToPresentationColor(
            chart.ResolveXAxisLabelTextColor(workbookTheme) ??
            ResolveDefaultOverlayColor(chart, workbookTheme));

    private static PresentationRgb ResolveYAxisLabelOverlayColor(ChartModel chart, WorkbookTheme workbookTheme) =>
        ToPresentationColor(
            chart.ResolveYAxisLabelTextColor(workbookTheme) ??
            ResolveDefaultOverlayColor(chart, workbookTheme));

    private static bool ShouldPrintLabel(
        ChartModel chart, int seriesIndex, int pointIndex, ChartRangeDataLabel? rangeLabel,
        ChartSeriesDataLabelFormat? series, ChartPointDataLabelFormat? point) =>
        rangeLabel is null
            ? ChartDataLabelTextPlanner.ShouldRenderLabel(chart, seriesIndex, pointIndex)
            : !string.IsNullOrEmpty(rangeLabel.Text) && point?.IsDeleted != true &&
              (series?.IsDeleted != true || point?.IsDeleted == false || !string.IsNullOrEmpty(point?.CustomTextXml));

    private static (ChartSeriesDataLabelFormat? Series, ChartPointDataLabelFormat? Point) GetDataLabelFormats(
        ChartModel chart, int seriesIndex, int pointIndex) =>
        (chart.SeriesDataLabelFormats.LastOrDefault(format => format.SeriesIndex == seriesIndex),
         chart.PointDataLabelFormats.LastOrDefault(format => format.SeriesIndex == seriesIndex && format.PointIndex == pointIndex));

    private static PresentationRgb ResolveDataLabelOverlayColor(
        ChartModel chart, WorkbookTheme workbookTheme,
        ChartSeriesDataLabelFormat? series = null, ChartPointDataLabelFormat? point = null) =>
        ToPresentationColor(
            point?.ResolveTextColor(workbookTheme) ??
            series?.ResolveTextColor(workbookTheme) ??
            chart.ResolveDataLabelTextColor(workbookTheme) ??
            ResolveDefaultOverlayColor(chart, workbookTheme));

    private static CellColor ResolveDefaultOverlayColor(ChartModel chart, WorkbookTheme workbookTheme) =>
        chart.ChartDefaultTextThemeColor?.Resolve(workbookTheme) ??
        chart.ChartDefaultTextColor ??
        CellColor.Black;

    private static PresentationRgb ToPresentationColor(CellColor? color) =>
        color is { } value ? PresentationRgb.FromCellColor(value) : Black;

    private static double NormalizeValue(double value, double min, double max) =>
        Math.Clamp((value - min) / Math.Max(0.000001, max - min), 0, 1);

    private static bool IsHorizontalBar(ChartType chartType) =>
        chartType is ChartType.Bar or ChartType.ThreeDBar or ChartType.StackedBar or ChartType.PercentStackedBar;
}
