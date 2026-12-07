using FreeX.Core.Model;

namespace FreeX.Core.Calc.AnalysisToolPak;

public enum AnalysisOutputCellKind
{
    Blank,
    Text,
    Number,
    Error,
    Formula,
}

/// <summary>
/// One cell of a Data Analysis tool's output table. Most tools write static values, as Excel's
/// Analysis ToolPak does; Moving Average and Exponential Smoothing write formulas
/// (Excel writes <c>=AVERAGE(A2:A4)</c>-style formulas for those two).
/// </summary>
public readonly record struct AnalysisOutputCell(
    AnalysisOutputCellKind Kind,
    string? Text = null,
    double Number = 0,
    string? NumberFormat = null,
    bool HasCachedNumber = false)
{
    public static AnalysisOutputCell Blank => default;

    public static AnalysisOutputCell FromText(string text) => new(AnalysisOutputCellKind.Text, text);

    public static AnalysisOutputCell FromNumber(double value, string? numberFormat = null) =>
        double.IsFinite(value)
            ? new(AnalysisOutputCellKind.Number, null, value, numberFormat)
            : FromError(double.IsNaN(value) ? "#DIV/0!" : "#NUM!");

    public static AnalysisOutputCell FromError(string code) => new(AnalysisOutputCellKind.Error, code);

    public static AnalysisOutputCell FromFormula(string formulaWithoutEquals, string? numberFormat = null) =>
        new(AnalysisOutputCellKind.Formula, formulaWithoutEquals, 0, numberFormat);

    public static AnalysisOutputCell NotAvailable => FromError("#N/A");

    /// <summary>
    /// A formula cell that also carries the value it evaluates to, so chart output can plot it
    /// before the workbook recalculates.
    /// </summary>
    public AnalysisOutputCell WithCachedNumber(double value) =>
        Kind == AnalysisOutputCellKind.Formula && double.IsFinite(value)
            ? this with { Number = value, HasCachedNumber = true }
            : this;

    /// <summary>The numeric value of a Number cell, or the cached value of a Formula cell.</summary>
    public double? NumericValue => Kind switch
    {
        AnalysisOutputCellKind.Number => Number,
        AnalysisOutputCellKind.Formula when HasCachedNumber => Number,
        _ => null,
    };

    public ScalarValue ToScalarValue() => Kind switch
    {
        AnalysisOutputCellKind.Text => new TextValue(Text ?? string.Empty),
        AnalysisOutputCellKind.Number => new NumberValue(Number),
        AnalysisOutputCellKind.Error => new ErrorValue(Text ?? "#N/A"),
        _ => BlankValue.Instance,
    };
}

/// <summary>
/// The rectangular output table a Data Analysis tool writes, anchored at its top-left cell.
/// Grows on demand while a tool lays its table out.
/// </summary>
public sealed class AnalysisOutputGrid
{
    private readonly Dictionary<(int Row, int Col), AnalysisOutputCell> _cells = [];

    public int RowCount { get; private set; }

    public int ColumnCount { get; private set; }

    public AnalysisOutputCell this[int row, int col] =>
        _cells.TryGetValue((row, col), out var cell) ? cell : AnalysisOutputCell.Blank;

    public IEnumerable<(int Row, int Col, AnalysisOutputCell Cell)> Cells =>
        _cells.OrderBy(pair => pair.Key.Row).ThenBy(pair => pair.Key.Col)
            .Select(pair => (pair.Key.Row, pair.Key.Col, pair.Value));

    public void Set(int row, int col, AnalysisOutputCell cell)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(row);
        ArgumentOutOfRangeException.ThrowIfNegative(col);
        RowCount = Math.Max(RowCount, row + 1);
        ColumnCount = Math.Max(ColumnCount, col + 1);
        if (cell.Kind == AnalysisOutputCellKind.Blank)
            _cells.Remove((row, col));
        else
            _cells[(row, col)] = cell;
    }

    public void Text(int row, int col, string text) => Set(row, col, AnalysisOutputCell.FromText(text));

    public void Number(int row, int col, double value, string? numberFormat = null) =>
        Set(row, col, AnalysisOutputCell.FromNumber(value, numberFormat));

    public void Error(int row, int col, string code) => Set(row, col, AnalysisOutputCell.FromError(code));

    /// <summary>Reserves a row/column so the table's extent includes trailing blank cells.</summary>
    public void Reserve(int rowCount, int columnCount)
    {
        RowCount = Math.Max(RowCount, rowCount);
        ColumnCount = Math.Max(ColumnCount, columnCount);
    }
}

public sealed record AnalysisToolResult(
    bool Success,
    AnalysisOutputGrid? Output,
    string? ErrorMessage,
    IReadOnlyList<AnalysisChartRequest> Charts)
{
    public static AnalysisToolResult Fail(string message) => new(false, null, message, []);

    public static AnalysisToolResult Ok(AnalysisOutputGrid output, IReadOnlyList<AnalysisChartRequest>? charts = null) =>
        new(true, output, null, charts ?? []);
}

public enum AnalysisChartKind
{
    /// <summary>Clustered column of the frequency column (Histogram chart output).</summary>
    Histogram,

    /// <summary>Actual vs forecast lines (Moving Average / Exponential Smoothing chart output).</summary>
    ActualVersusForecast,

    /// <summary>Scatter of residuals against one X variable (Regression residual plots).</summary>
    ResidualPlot,

    /// <summary>Scatter of Y and predicted Y against one X variable (Regression line fit plots).</summary>
    LineFitPlot,

    /// <summary>Scatter of sorted Y against percentile (Regression normal probability plot).</summary>
    NormalProbabilityPlot,
}

/// <summary>
/// A chart a tool asks to be embedded next to its output, with every range expressed as
/// zero-based offsets into the output grid (or into the input, for <see cref="InputSeries"/>).
/// </summary>
public sealed record AnalysisChartRequest(
    AnalysisChartKind Kind,
    string Title,
    string XAxisTitle,
    string YAxisTitle,
    IReadOnlyList<AnalysisChartSeries> Series);

/// <summary>A chart series whose categories and values are column slices of the output or the input.</summary>
public sealed record AnalysisChartSeries(
    string Name,
    AnalysisGridSlice? Categories,
    AnalysisGridSlice Values);

public enum AnalysisSliceSource
{
    /// <summary>The tool's output grid.</summary>
    Output,

    /// <summary>The tool's (first) input range, e.g. the series being smoothed or Regression's Y range.</summary>
    Input,

    /// <summary>The tool's second input range, e.g. Regression's X range.</summary>
    SecondInput,
}

/// <summary>
/// A single-column run of cells: rows <c>FirstRow..LastRow</c> of column <c>Column</c>, zero-based,
/// in the grid named by <c>Source</c>.
/// </summary>
/// <remarks>When <c>Horizontal</c> is set the slice runs along row <c>Column</c> from column <c>FirstRow</c> to <c>LastRow</c>.</remarks>
public readonly record struct AnalysisGridSlice(
    int Column,
    int FirstRow,
    int LastRow,
    AnalysisSliceSource Source = AnalysisSliceSource.Output,
    bool Horizontal = false);
