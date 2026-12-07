using FreeX.Core.Model;

namespace FreeX.Core.Calc.AnalysisToolPak;

public enum AnalysisGrouping
{
    Columns,
    Rows,
}

/// <summary>
/// A block of worksheet values handed to a tool, with where it came from so tools that write
/// formulas (Moving Average, Exponential Smoothing) can point back at it.
/// </summary>
public sealed class AnalysisRangeData
{
    private readonly ScalarValue[,] _values;

    public AnalysisRangeData(ScalarValue[,] values, uint startRow = 1, uint startColumn = 1, string? sheetName = null)
    {
        _values = values ?? throw new ArgumentNullException(nameof(values));
        StartRow = startRow;
        StartColumn = startColumn;
        SheetName = sheetName;
    }

    public int RowCount => _values.GetLength(0);

    public int ColumnCount => _values.GetLength(1);

    /// <summary>1-based worksheet row of the first value.</summary>
    public uint StartRow { get; }

    /// <summary>1-based worksheet column of the first value.</summary>
    public uint StartColumn { get; }

    /// <summary>Sheet the values came from, or null when it is the output sheet.</summary>
    public string? SheetName { get; }

    public ScalarValue this[int row, int col] => _values[row, col] ?? BlankValue.Instance;

    public static AnalysisRangeData FromNumbers(double?[,] numbers, uint startRow = 1, uint startColumn = 1)
    {
        var values = new ScalarValue[numbers.GetLength(0), numbers.GetLength(1)];
        for (var r = 0; r < numbers.GetLength(0); r++)
        for (var c = 0; c < numbers.GetLength(1); c++)
            values[r, c] = numbers[r, c] is { } n ? new NumberValue(n) : BlankValue.Instance;
        return new AnalysisRangeData(values, startRow, startColumn);
    }

    public static AnalysisRangeData FromRows(params object?[][] rows)
    {
        var columnCount = rows.Length == 0 ? 0 : rows.Max(row => row.Length);
        var values = new ScalarValue[rows.Length, columnCount];
        for (var r = 0; r < rows.Length; r++)
        for (var c = 0; c < columnCount; c++)
        {
            values[r, c] = c < rows[r].Length ? rows[r][c] switch
            {
                null => BlankValue.Instance,
                string s => new TextValue(s),
                bool b => new BoolValue(b),
                IConvertible n => new NumberValue(Convert.ToDouble(n, System.Globalization.CultureInfo.InvariantCulture)),
                _ => BlankValue.Instance,
            } : BlankValue.Instance;
        }

        return new AnalysisRangeData(values);
    }

    /// <summary>One series (a column, or a row when grouped by rows) of the range.</summary>
    internal AnalysisSeries GetSeries(int index, AnalysisGrouping grouping, bool labels)
    {
        var length = grouping == AnalysisGrouping.Columns ? RowCount : ColumnCount;
        var cells = new ScalarValue[length];
        for (var i = 0; i < length; i++)
            cells[i] = grouping == AnalysisGrouping.Columns ? this[i, index] : this[index, i];

        return new AnalysisSeries(cells, labels);
    }

    internal int SeriesCount(AnalysisGrouping grouping) =>
        grouping == AnalysisGrouping.Columns ? ColumnCount : RowCount;

    /// <summary>Worksheet address (relative, A1 style) of a cell inside the range.</summary>
    internal string Address(int row, int col)
    {
        var text = ColumnLetters(StartColumn + (uint)col) + (StartRow + (uint)row).ToString(System.Globalization.CultureInfo.InvariantCulture);
        return SheetName is null ? text : SheetNameFormatter.QuoteIfNeeded(SheetName) + "!" + text;
    }

    internal static string ColumnLetters(uint column)
    {
        var letters = string.Empty;
        while (column > 0)
        {
            var rem = (int)((column - 1) % 26);
            letters = (char)('A' + rem) + letters;
            column = (column - 1) / 26;
        }

        return letters;
    }
}

/// <summary>One column or row of input, split into its optional label and its data cells.</summary>
internal sealed class AnalysisSeries
{
    public AnalysisSeries(ScalarValue[] cells, bool labels)
    {
        if (labels && cells.Length > 0)
        {
            Label = cells[0] is BlankValue ? null : AnalysisText.Display(cells[0]);
            Cells = cells[1..];
        }
        else
        {
            Cells = cells;
        }
    }

    public string? Label { get; }

    public ScalarValue[] Cells { get; }
}
