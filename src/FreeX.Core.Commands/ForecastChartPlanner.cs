using FreeX.Core.Model;

namespace FreeX.Core.Commands;

/// <summary>
/// Describes the column layout that <see cref="ForecastSheetCommand"/> writes to a generated
/// forecast sheet so the chart planner can be decoupled from the generator's internals.
/// Columns A-C are always Timeline, Actual values and Forecast; D-E hold optional lower and upper
/// confidence bounds.
/// </summary>
public readonly record struct ForecastChartLayout(
    SheetId Sheet,
    uint HeaderRow,
    uint LastRow,
    bool IncludeConfidenceInterval = true)
{
    /// <summary>1-based column holding the timeline / category values.</summary>
    public const uint TimelineColumn = 1;

    /// <summary>1-based column holding the historical actual values.</summary>
    public const uint ActualColumn = 2;

    /// <summary>1-based column holding the forecast values.</summary>
    public const uint ForecastColumn = 3;

    /// <summary>1-based column holding the lower confidence bound.</summary>
    public const uint LowerBoundColumn = 4;

    /// <summary>1-based column holding the upper confidence bound.</summary>
    public const uint UpperBoundColumn = 5;
}

/// <summary>
/// Pure, deterministic planner that turns a generated forecast-sheet layout into the chart
/// definition the existing chart-create path (<see cref="AddChartCommand"/> / <see cref="ChartModel"/>)
/// consumes: a line or column chart plotting Actual, Forecast and the lower/upper confidence bounds
/// against the timeline category axis. Has no WPF dependency and is fully unit-testable.
/// </summary>
public static class ForecastChartPlanner
{
    // Series indexes (0-based) as interpreted by ChartTypeSupport given FirstColIsCategories=true.
    private const int ActualSeriesIndex = 0;
    private const int ForecastSeriesIndex = 1;
    private const int LowerBoundSeriesIndex = 2;
    private const int UpperBoundSeriesIndex = 3;

    // Lighter grey for the confidence bounds so they read as a secondary band.
    private static readonly CellColor ConfidenceBoundColor = new(170, 170, 170);

    /// <summary>
    /// Build the forecast chart definition for the given layout and chart type. Line is the default.
    /// </summary>
    public static ChartModel Plan(ForecastChartLayout layout, ChartType chartType = ChartType.Line)
    {
        chartType = chartType is ChartType.Line or ChartType.Column ? chartType : ChartType.Line;
        var dataRange = new GridRange(
            new CellAddress(layout.Sheet, layout.HeaderRow, ForecastChartLayout.TimelineColumn),
            new CellAddress(
                layout.Sheet,
                layout.LastRow,
                layout.IncludeConfidenceInterval ? ForecastChartLayout.UpperBoundColumn : ForecastChartLayout.ForecastColumn));

        return new ChartModel
        {
            Type = chartType,
            DataRange = dataRange,
            FirstColIsCategories = true,
            FirstRowIsHeader = true,
            Title = "Forecast",
            ShowLegend = true,
            LegendPosition = ChartLegendPosition.Bottom,
            LegendFontSize = 10,
            // Place to the right of the readable five-column forecast table while keeping the
            // chart inside a common first viewport.
            Left = 550,
            Top = 20,
            Width = 400,
            Height = 280,
            SeriesFormats = CreateSeriesFormats(layout, chartType),
        };
    }

    private static List<ChartSeriesFormat> CreateSeriesFormats(ForecastChartLayout layout, ChartType chartType)
    {
        if (chartType != ChartType.Line)
            return [];

        // Actual and Forecast keep their default theme colours but render as solid lines with
        // markers so the historical and projected segments read clearly.
        var formats = new List<ChartSeriesFormat>
        {
            new(ActualSeriesIndex, DashStyle: ChartLineDashStyle.Solid, MarkerStyle: ChartMarkerStyle.Circle),
            new(ForecastSeriesIndex, DashStyle: ChartLineDashStyle.Solid, MarkerStyle: ChartMarkerStyle.Circle),
        };

        if (!layout.IncludeConfidenceInterval)
            return formats;

        // Confidence bounds are a secondary dashed band.
        formats.Add(new ChartSeriesFormat(
            LowerBoundSeriesIndex,
            StrokeColor: ConfidenceBoundColor,
            DashStyle: ChartLineDashStyle.Dash,
            MarkerStyle: ChartMarkerStyle.None));
        formats.Add(new ChartSeriesFormat(
            UpperBoundSeriesIndex,
            StrokeColor: ConfidenceBoundColor,
            DashStyle: ChartLineDashStyle.Dash,
            MarkerStyle: ChartMarkerStyle.None));
        return formats;
    }
}
