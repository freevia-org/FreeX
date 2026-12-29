using System.Globalization;
using System.Text.RegularExpressions;
using FreeX.Core.Calc.AnalysisToolPak;
using FreeX.Core.Model;

namespace FreeX.Core.Commands;

/// <summary>Where a tool's input range lives, so chart series can point back at it.</summary>
public sealed record AnalysisChartInput(SheetId SheetId, string SheetName, AnalysisRangeData Data);

/// <summary>
/// Turns the chart requests of a Data Analysis tool (Histogram, Moving Average, Exponential
/// Smoothing, Regression plots) into embedded charts placed beside the output table, as Excel's
/// Analysis ToolPak does.
/// </summary>
/// <remarks>
/// A chart whose series are all adjacent columns of the output table, each under its own
/// header cell (Histogram, Normal Probability Plot), plots that table live. Any other chart
/// (series drawn from the input range, or from different sheets) keeps each series' worksheet
/// reference for saving plus the values it had when the tool ran for drawing, the same way
/// FreeX holds a chart opened from a file whose series cannot share one data range.
/// </remarks>
public static class AnalysisChartPlanner
{
    /// <summary>Excel's default embedded chart size (5 in x 3 in).</summary>
    public const double ChartWidth = 480;
    public const double ChartHeight = 288;

    private readonly record struct ResolvedSlice(
        SheetId SheetId,
        string SheetName,
        uint FirstRow,
        uint FirstColumn,
        uint LastRow,
        uint LastColumn,
        IReadOnlyList<ScalarValue> Values);

    /// <summary>
    /// Builds every requested chart, stacked down the sheet to the right of the output table
    /// whose top-left cell is (<paramref name="top"/>, <paramref name="left"/>).
    /// </summary>
    public static IReadOnlyList<ChartModel> Plan(
        IReadOnlyList<AnalysisChartRequest> requests,
        AnalysisOutputGrid output,
        Sheet outputSheet,
        uint top,
        uint left,
        AnalysisChartInput? input,
        AnalysisChartInput? secondInput,
        IReadOnlyList<Guid>? chartIds = null)
    {
        ArgumentNullException.ThrowIfNull(requests);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(outputSheet);
        var charts = new List<ChartModel>(requests.Count);
        var chartLeft = ColumnLeft(outputSheet, left + (uint)output.ColumnCount + 1);
        var chartTop = RowTop(outputSheet, top);
        foreach (var request in requests)
        {
            Guid? id = chartIds is not null && charts.Count < chartIds.Count ? chartIds[charts.Count] : null;
            if (Build(request, output, outputSheet, top, left, input, secondInput, id) is not { } chart)
                continue;
            chart.Left = chartLeft;
            chart.Top = chartTop + charts.Count * (ChartHeight + 16);
            chart.Width = ChartWidth;
            chart.Height = ChartHeight;
            charts.Add(chart);
        }

        return charts;
    }

    /// <summary>Builds one chart, or null when a series refers to an input the tool was not given.</summary>
    public static ChartModel? Build(
        AnalysisChartRequest request,
        AnalysisOutputGrid output,
        Sheet outputSheet,
        uint top,
        uint left,
        AnalysisChartInput? input,
        AnalysisChartInput? secondInput,
        Guid? id = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Series.Count == 0)
            return null;

        var type = request.Kind switch
        {
            AnalysisChartKind.Histogram => ChartType.Column,
            AnalysisChartKind.ActualVersusForecast => ChartType.Line,
            _ => ChartType.Scatter,
        };
        var chart = new ChartModel
        {
            Id = id ?? Guid.NewGuid(),
            Type = type,
            Title = request.Title,
            XAxisTitle = request.XAxisTitle,
            YAxisTitle = request.YAxisTitle,
            ShowLegend = true,
            LegendPosition = ChartLegendPosition.Right,
        };

        if (!TryBuildLive(chart, request, output, outputSheet, top, left)
            && !TryBuildFromSnapshot(chart, request, output, outputSheet, top, left, input, secondInput))
        {
            return null;
        }

        ApplySeriesStyle(chart, request);
        return chart;
    }

    private static void ApplySeriesStyle(ChartModel chart, AnalysisChartRequest request)
    {
        switch (request.Kind)
        {
            case AnalysisChartKind.Histogram when request.Series.Count > 1:
                // Excel draws Cumulative % as a line with markers on a secondary 0-100% axis.
                chart.ComboLineSeriesIndexes = [1];
                chart.SecondaryAxisSeriesIndexes = [1];
                chart.ShowSecondaryAxis = true;
                chart.SeriesFormats = [new ChartSeriesFormat(1, MarkerStyle: ChartMarkerStyle.Square)];
                break;
            case AnalysisChartKind.ActualVersusForecast:
                chart.SeriesFormats =
                [
                    new ChartSeriesFormat(0, MarkerStyle: ChartMarkerStyle.Diamond),
                    new ChartSeriesFormat(1, MarkerStyle: ChartMarkerStyle.Square),
                ];
                break;
            case AnalysisChartKind.ResidualPlot or AnalysisChartKind.LineFitPlot or AnalysisChartKind.NormalProbabilityPlot:
                // The ToolPak's XY plots are markers only.
                chart.SeriesFormats = Enumerable.Range(0, request.Series.Count)
                    .Select(index => new ChartSeriesFormat(index, MarkerStyle: index == 0 ? ChartMarkerStyle.Diamond : ChartMarkerStyle.Square, NoLine: true))
                    .ToList();
                break;
        }
    }

    /// <summary>
    /// Plots the output table directly when the series are consecutive output columns sharing one
    /// row span, each headed by its series name, with the category (or X) column just before them.
    /// </summary>
    private static bool TryBuildLive(ChartModel chart, AnalysisChartRequest request, AnalysisOutputGrid output, Sheet sheet, uint top, uint left)
    {
        var first = request.Series[0];
        if (first.Categories is not { } categories
            || categories.Source != AnalysisSliceSource.Output
            || categories.Horizontal
            || categories.FirstRow < 1)
        {
            return false;
        }

        for (var i = 0; i < request.Series.Count; i++)
        {
            var series = request.Series[i];
            var values = series.Values;
            if (series.Categories != categories
                || values.Source != AnalysisSliceSource.Output
                || values.Horizontal
                || values.FirstRow != categories.FirstRow
                || values.LastRow != categories.LastRow
                || values.Column != categories.Column + 1 + i)
            {
                return false;
            }

            var header = output[values.FirstRow - 1, values.Column];
            if (header.Kind != AnalysisOutputCellKind.Text || !string.Equals(header.Text, series.Name, StringComparison.Ordinal))
                return false;
        }

        chart.DataRange = new GridRange(
            new CellAddress(sheet.Id, top + (uint)categories.FirstRow - 1, left + (uint)categories.Column),
            new CellAddress(sheet.Id, top + (uint)categories.LastRow, left + (uint)categories.Column + (uint)request.Series.Count));
        chart.FirstRowIsHeader = true;
        // A scatter chart reads its X values from the first column without treating it as categories.
        chart.FirstColIsCategories = chart.Type != ChartType.Scatter;
        return true;
    }

    /// <summary>
    /// Keeps each series' own worksheet references (written to the file as Excel would) and the
    /// values the tool saw, which the chart draws from.
    /// </summary>
    private static bool TryBuildFromSnapshot(
        ChartModel chart,
        AnalysisChartRequest request,
        AnalysisOutputGrid output,
        Sheet sheet,
        uint top,
        uint left,
        AnalysisChartInput? input,
        AnalysisChartInput? secondInput)
    {
        var embedded = new List<ChartEmbeddedSeriesData>(request.Series.Count);
        var formulas = new List<ChartSeriesVerbatimFormulas>(request.Series.Count);
        for (var i = 0; i < request.Series.Count; i++)
        {
            var series = request.Series[i];
            if (Resolve(series.Values, output, sheet, top, left, input, secondInput) is not { } values)
                return false;
            ResolvedSlice? categories = null;
            if (series.Categories is { } categorySlice)
            {
                categories = Resolve(categorySlice, output, sheet, top, left, input, secondInput);
                if (categories is null)
                    return false;
            }

            embedded.Add(new ChartEmbeddedSeriesData(
                i,
                series.Name,
                categories is { } c ? c.Values.Select(v => CategoryText(v, chart.Type)).ToList() : [],
                values.Values.Select(v => v is NumberValue n && double.IsFinite(n.Value) ? n.Value : (double?)null).ToList()));
            formulas.Add(new ChartSeriesVerbatimFormulas(i, Reference(values), categories is { } cat ? Reference(cat) : null, null));
        }

        // A one-row placeholder range on the chart's own sheet: the chart draws from the snapshot
        // above, and the per-series references are what gets saved. An XY chart's writer takes one
        // series per column after the X column, so its placeholder spans that many columns.
        var anchor = new CellAddress(sheet.Id, top, left);
        var width = chart.Type == ChartType.Scatter ? (uint)request.Series.Count : 0u;
        chart.DataRange = new GridRange(anchor, new CellAddress(sheet.Id, top, Math.Min(CellAddress.MaxCol, left + width)));
        chart.FirstRowIsHeader = false;
        chart.FirstColIsCategories = false;
        chart.EmbeddedSeriesData = embedded;
        chart.VerbatimSeriesFormulas = formulas;
        return true;
    }

    private static string CategoryText(ScalarValue value, ChartType type) => value switch
    {
        NumberValue number => number.Value.ToString(type == ChartType.Scatter ? "R" : "G", CultureInfo.InvariantCulture),
        TextValue text => text.Value,
        BoolValue boolean => boolean.Value ? "TRUE" : "FALSE",
        ErrorValue error => error.Code,
        _ => string.Empty,
    };

    private static ResolvedSlice? Resolve(
        AnalysisGridSlice slice,
        AnalysisOutputGrid output,
        Sheet sheet,
        uint top,
        uint left,
        AnalysisChartInput? input,
        AnalysisChartInput? secondInput)
    {
        if (slice.LastRow < slice.FirstRow || slice.FirstRow < 0 || slice.Column < 0)
            return null;
        var count = slice.LastRow - slice.FirstRow + 1;
        var values = new ScalarValue[count];
        (int Row, int Col) At(int i) => slice.Horizontal ? (slice.Column, slice.FirstRow + i) : (slice.FirstRow + i, slice.Column);

        if (slice.Source == AnalysisSliceSource.Output)
        {
            for (var i = 0; i < count; i++)
            {
                var cell = output[At(i).Row, At(i).Col];
                values[i] = cell.NumericValue is { } number ? new NumberValue(number) : cell.ToScalarValue();
            }

            var (r0, c0) = At(0);
            var (r1, c1) = At(count - 1);
            return new ResolvedSlice(sheet.Id, sheet.Name, top + (uint)r0, left + (uint)c0, top + (uint)r1, left + (uint)c1, values);
        }

        var source = slice.Source == AnalysisSliceSource.Input ? input : secondInput;
        if (source is null)
            return null;
        var data = source.Data;
        var (lastRow, lastCol) = At(count - 1);
        if (lastRow >= data.RowCount || lastCol >= data.ColumnCount)
            return null;
        for (var i = 0; i < count; i++)
            values[i] = data[At(i).Row, At(i).Col];
        var (startRow, startCol) = At(0);
        return new ResolvedSlice(
            source.SheetId,
            source.SheetName,
            data.StartRow + (uint)startRow,
            data.StartColumn + (uint)startCol,
            data.StartRow + (uint)lastRow,
            data.StartColumn + (uint)lastCol,
            values);
    }

    private static string Reference(ResolvedSlice slice) =>
        QuoteSheetName(slice.SheetName) + "!" +
        AbsoluteCell(slice.FirstRow, slice.FirstColumn) + ":" + AbsoluteCell(slice.LastRow, slice.LastColumn);

    private static string AbsoluteCell(uint row, uint column) =>
        "$" + ColumnLetters(column) + "$" + row.ToString(CultureInfo.InvariantCulture);

    private static string ColumnLetters(uint column)
    {
        var letters = string.Empty;
        while (column > 0)
        {
            column--;
            letters = (char)('A' + (int)(column % 26)) + letters;
            column /= 26;
        }

        return letters;
    }

    private static string QuoteSheetName(string name)
    {
        var plain = Regex.IsMatch(name, @"^[A-Za-z_][A-Za-z0-9_.]*$")
            && !Regex.IsMatch(name, @"^[A-Za-z]{1,3}[0-9]+$")
            && !Regex.IsMatch(name, @"^[Rr][0-9]*[Cc][0-9]*$");
        return plain ? name : "'" + name.Replace("'", "''", StringComparison.Ordinal) + "'";
    }

    // Same pixel units as other chart placement code (Excel's column pixels, width * 7 + 5).
    private static double ColumnLeft(Sheet sheet, uint column) =>
        CumulativeSize(sheet.ColumnWidths.Select(kv => new KeyValuePair<uint, double>(kv.Key, ExcelColumnWidthConverter.ColumnWidthToPixels(kv.Value))), ExcelColumnWidthConverter.ColumnWidthToPixels(sheet.DefaultColumnWidth), column);

    private static double RowTop(Sheet sheet, uint row) =>
        CumulativeSize(sheet.RowHeights, sheet.DefaultRowHeight, row);

    private static double CumulativeSize(IEnumerable<KeyValuePair<uint, double>> customSizes, double defaultSize, uint index)
    {
        if (index <= 1)
            return 0;
        var total = (index - 1) * defaultSize;
        foreach (var (i, size) in customSizes)
        {
            if (i < index)
                total += size - defaultSize;
        }

        return Math.Max(0, total);
    }
}
