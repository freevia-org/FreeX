using FreeX.Core.Model;
using FreeX.App.Presentation.Text;

namespace FreeX.App.Presentation.Charts;

/// <summary>Live values read from an independently referenced worksheet range.</summary>
public sealed record ChartSeriesValueData(
    IReadOnlyList<double?>? Values, IReadOnlyList<string>? DisplayValues, IReadOnlyList<string>? Categories = null,
    IReadOnlyList<double?>? XValues = null, IReadOnlyList<double?>? SizeValues = null, string? Name = null,
    IReadOnlyList<int>? VisiblePointIndexes = null, bool SourceVisible = true,
    IReadOnlyList<double?>? CategoryDatePositions = null);

/// <summary>
/// One series of numeric data fed to the layout engine. <see cref="Values"/> is in category order;
/// a null entry is a blank/gap point. For scatter series <see cref="XValues"/> carries the explicit
/// x coordinate of each point (otherwise the category index is used).
/// </summary>
public sealed class ChartSeriesData
{
    public required int SeriesIndex { get; init; }
    public string? Name { get; set; }
    public required IReadOnlyList<double?> Values { get; set; }
    /// <summary>Source cells' formatted text, when available, for chart data-table rows.</summary>
    public IReadOnlyList<string>? DisplayValues { get; set; }
    public IReadOnlyList<double>? XValues { get; set; }
    public IReadOnlyList<string>? XDisplayValues { get; set; }
    public IReadOnlyList<string>? SizeDisplayValues { get; set; }

    /// <summary>
    /// For bubble series: the per-point size dimension (same order as <see cref="Values"/>). A null
    /// or missing entry falls back to a default size. Ignored by non-bubble chart types.
    /// </summary>
    public IReadOnlyList<double?>? SizeValues { get; set; }

    /// <summary>For volume-stock charts: the volume column, aligned with the OHLC values.</summary>
    public IReadOnlyList<double?>? VolumeValues { get; set; }
    public IReadOnlyList<string>? VolumeDisplayValues { get; set; }
    public IReadOnlyList<string>? HighDisplayValues { get; set; }
    public IReadOnlyList<string>? LowDisplayValues { get; set; }
    public IReadOnlyList<string>? OpenDisplayValues { get; set; }

    /// <summary>Source name of the volume dimension for a volume-stock chart.</summary>
    public string? StockVolumeName { get; set; }

    /// <summary>
    /// For stock series: the per-category high values (same order as <see cref="Values"/>, which then
    /// carries the close). When set, <see cref="LowValues"/> must also be set; <see cref="OpenValues"/>
    /// is optional (open-high-low-close). Ignored by non-stock chart types.
    /// </summary>
    public IReadOnlyList<double?>? HighValues { get; set; }

    /// <summary>For stock series: the per-category low values. See <see cref="HighValues"/>.</summary>
    public IReadOnlyList<double?>? LowValues { get; set; }

    /// <summary>For stock series: the per-category open values (open-high-low-close). Optional.</summary>
    public IReadOnlyList<double?>? OpenValues { get; set; }

    /// <summary>
    /// For stock series: the legend names of the merged columns in plotting order (Open?, High, Low, Close),
    /// taken from the header cells. Null falls back to the English column roles.
    /// </summary>
    public IReadOnlyList<string>? StockLegendNames { get; set; }
}

/// <summary>
/// Portable chart source data after embedded-cache fallback, row/column transposition, source
/// mapping, category formatting, and family-specific series extraction have been resolved.
/// </summary>
public sealed class ChartDataPlan
{
    public required IReadOnlyList<string> Categories { get; init; }
    public required IReadOnlyList<ChartSeriesData> Series { get; init; }
}

/// <summary>
/// Input to <see cref="ChartLayoutEngine"/>: the chart definition, the resolved numeric series data,
/// the category labels, the plot rectangle to lay out inside, and the text measurer used for any
/// label-size-dependent placement. Decoupling the numeric data from cell lookup keeps the layer
/// portable — the desktop hosts resolve cells/embedded caches into <see cref="ChartSeriesData"/>
/// before calling the engine.
/// </summary>
public sealed class ChartLayoutRequest
{
    public required ChartModel Chart { get; init; }
    public required IReadOnlyList<string> Categories { get; init; }
    public required IReadOnlyList<ChartSeriesData> Series { get; init; }
    /// <summary>OLE date coordinates retained separately from formatted category labels.</summary>
    public double[]? CategoryDatePositions { get; init; }
    /// <summary>Original point indexes when hidden source rows or columns were removed.</summary>
    public IReadOnlyList<int>? SourcePointIndexes { get; init; }

    /// <summary>Rendering-only number formats keyed by displayed series and point indexes.</summary>
    public IReadOnlyDictionary<(int Series, int Point), string>? SourceDataLabelNumberFormats { get; init; }

    /// <summary>Keep category groups visible while a data table supplies the leaf labels.</summary>
    public bool SuppressCategoryTickLabels { get; init; }

    /// <summary>Formatted table cells, with one list per row, when the host can resolve source cells.</summary>
    public IReadOnlyList<IReadOnlyList<string>>? DataTableRows { get; init; }
    public required PlotRect PlotArea { get; init; }
    public required ITextMeasurer TextMeasurer { get; init; }
    public WorkbookTheme Theme { get; init; } = WorkbookTheme.Office;

    /// <summary>
    /// When true (the default) the legend gutter is carved out of <see cref="PlotArea"/>. Hosts that
    /// already know the final plot rectangle (their own renderer reserved the legend) set this to false
    /// so the series are laid out inside <see cref="PlotArea"/> unchanged.
    /// </summary>
    public bool ReserveLegendGutter { get; init; } = true;

    /// <summary>
    /// The chart object's full pixel size. Manual (dragged) plot-area, legend and data-label layouts are
    /// fractions of the chart space, so they are honored only when both are positive (0 = unknown).
    /// </summary>
    public double ChartWidth { get; init; }

    public double ChartHeight { get; init; }

    /// <summary>
    /// Gutters (px) the plot gives up to axis titles on its edges, so a titled axis keeps
    /// its title inside the chart instead of drawing over the tick labels or the legend. Resolved by the engine
    /// from the laid-out axes (see <see cref="ChartLayoutEngine.Layout"/>); hosts leave these at zero.
    /// </summary>
    public double AxisTitleGutterLeft { get; init; }

    public double AxisTitleGutterRight { get; init; }

    public double AxisTitleGutterBottom { get; init; }

    public double AxisTitleGutterTop { get; init; }

    /// <summary>A copy of this request that carries the chart object's pixel size.</summary>
    public ChartLayoutRequest WithChartSize(double chartWidth, double chartHeight) =>
        Clone(chartWidth, chartHeight, AxisTitleGutterLeft, AxisTitleGutterRight, AxisTitleGutterBottom, AxisTitleGutterTop);

    /// <summary>A copy of this request that reserves the given axis-title gutters.</summary>
    public ChartLayoutRequest WithAxisTitleGutters(double left, double right, double bottom, double top) =>
        Clone(ChartWidth, ChartHeight, left, right, bottom, top);

    /// <summary>A rendering-only chart projection with resolved workbook references.</summary>
    public ChartLayoutRequest WithChart(ChartModel chart) =>
        new()
        {
            Chart = chart,
            Categories = Categories,
            CategoryDatePositions = CategoryDatePositions,
            Series = Series,
            SourcePointIndexes = SourcePointIndexes,
            SourceDataLabelNumberFormats = SourceDataLabelNumberFormats,
            SuppressCategoryTickLabels = SuppressCategoryTickLabels,
            DataTableRows = DataTableRows,
            PlotArea = PlotArea,
            TextMeasurer = TextMeasurer,
            Theme = Theme,
            ReserveLegendGutter = ReserveLegendGutter,
            ChartWidth = ChartWidth,
            ChartHeight = ChartHeight,
            AxisTitleGutterLeft = AxisTitleGutterLeft,
            AxisTitleGutterRight = AxisTitleGutterRight,
            AxisTitleGutterBottom = AxisTitleGutterBottom,
            AxisTitleGutterTop = AxisTitleGutterTop,
        };

    /// <summary>A copy of this request with a host-reserved plot rectangle.</summary>
    public ChartLayoutRequest WithPlotArea(PlotRect plotArea) =>
        new()
        {
            Chart = Chart,
            Categories = Categories,
            CategoryDatePositions = CategoryDatePositions,
            Series = Series,
            SourcePointIndexes = SourcePointIndexes,
            SourceDataLabelNumberFormats = SourceDataLabelNumberFormats,
            SuppressCategoryTickLabels = SuppressCategoryTickLabels,
            DataTableRows = DataTableRows,
            PlotArea = plotArea,
            TextMeasurer = TextMeasurer,
            Theme = Theme,
            ReserveLegendGutter = ReserveLegendGutter,
            ChartWidth = ChartWidth,
            ChartHeight = ChartHeight,
            AxisTitleGutterLeft = AxisTitleGutterLeft,
            AxisTitleGutterRight = AxisTitleGutterRight,
            AxisTitleGutterBottom = AxisTitleGutterBottom,
            AxisTitleGutterTop = AxisTitleGutterTop,
        };

    public ChartLayoutRequest WithTheme(WorkbookTheme theme) =>
        Clone(ChartWidth, ChartHeight, AxisTitleGutterLeft, AxisTitleGutterRight,
            AxisTitleGutterBottom, AxisTitleGutterTop, theme: theme);

    public ChartLayoutRequest WithDataTableRows(IReadOnlyList<IReadOnlyList<string>> rows) =>
        Clone(ChartWidth, ChartHeight, AxisTitleGutterLeft, AxisTitleGutterRight,
            AxisTitleGutterBottom, AxisTitleGutterTop, dataTableRows: rows);

    public ChartLayoutRequest WithSuppressedCategoryTickLabels() =>
        Clone(ChartWidth, ChartHeight, AxisTitleGutterLeft, AxisTitleGutterRight,
            AxisTitleGutterBottom, AxisTitleGutterTop, suppressCategoryTickLabels: true);

    /// <summary>A copy with series in their display order, retaining their stable indexes.</summary>
    public ChartLayoutRequest WithSeries(IReadOnlyList<ChartSeriesData> series) =>
        Clone(ChartWidth, ChartHeight, AxisTitleGutterLeft, AxisTitleGutterRight,
            AxisTitleGutterBottom, AxisTitleGutterTop, series);

    /// <summary>A rendering copy with resolved category labels.</summary>
    public ChartLayoutRequest WithCategories(IReadOnlyList<string> categories) =>
        Clone(ChartWidth, ChartHeight, AxisTitleGutterLeft, AxisTitleGutterRight,
            AxisTitleGutterBottom, AxisTitleGutterTop, categories: categories);

    public ChartLayoutRequest WithSourceDataLabelNumberFormats(IReadOnlyDictionary<(int Series, int Point), string> formats) =>
        Clone(ChartWidth, ChartHeight, AxisTitleGutterLeft, AxisTitleGutterRight,
            AxisTitleGutterBottom, AxisTitleGutterTop, sourceDataLabelNumberFormats: formats);

    private ChartLayoutRequest Clone(
        double chartWidth,
        double chartHeight,
        double gutterLeft,
        double gutterRight,
        double gutterBottom,
        double gutterTop,
        IReadOnlyList<ChartSeriesData>? series = null,
        bool? suppressCategoryTickLabels = null,
        IReadOnlyList<IReadOnlyList<string>>? dataTableRows = null,
        WorkbookTheme? theme = null,
        IReadOnlyDictionary<(int Series, int Point), string>? sourceDataLabelNumberFormats = null,
        IReadOnlyList<string>? categories = null) =>
        new()
        {
            Chart = Chart,
            Categories = categories ?? Categories,
            CategoryDatePositions = CategoryDatePositions,
            Series = series ?? Series,
            SourcePointIndexes = SourcePointIndexes,
            SourceDataLabelNumberFormats = sourceDataLabelNumberFormats ?? SourceDataLabelNumberFormats,
            SuppressCategoryTickLabels = suppressCategoryTickLabels ?? SuppressCategoryTickLabels,
            DataTableRows = dataTableRows ?? DataTableRows,
            PlotArea = PlotArea,
            TextMeasurer = TextMeasurer,
            Theme = theme ?? Theme,
            ReserveLegendGutter = ReserveLegendGutter,
            ChartWidth = chartWidth,
            ChartHeight = chartHeight,
            AxisTitleGutterLeft = gutterLeft,
            AxisTitleGutterRight = gutterRight,
            AxisTitleGutterBottom = gutterBottom,
            AxisTitleGutterTop = gutterTop,
        };
}
