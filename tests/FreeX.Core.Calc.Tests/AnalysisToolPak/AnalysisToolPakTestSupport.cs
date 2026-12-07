using FreeX.Core.Calc;
using FreeX.Core.Calc.AnalysisToolPak;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Calc.Tests.AnalysisToolPak;

/// <summary>
/// Cross-checks ToolPak numbers against FreeX's own worksheet functions (which carry their own
/// Excel parity tests): the ToolPak must print what =T.TEST(...), =LINEST(...) etc. return.
/// </summary>
internal static class AnalysisToolPakTestSupport
{
    /// <summary>Evaluates <paramref name="formula"/> on a sheet whose columns A, B, C... hold <paramref name="columns"/>.</summary>
    public static double Excel(string formula, params double[][] columns)
    {
        var workbook = new Workbook("probe");
        var sheet = workbook.AddSheet("Sheet1");
        for (var c = 0; c < columns.Length; c++)
        for (var r = 0; r < columns[c].Length; r++)
            sheet.SetCell(new CellAddress(sheet.Id, (uint)r + 1, (uint)c + 1), new NumberValue(columns[c][r]));
        var target = new CellAddress(sheet.Id, 1, 30);
        sheet.SetCell(target, Cell.FromFormula(formula));
        new RecalcEngine(new DependencyGraph(), new FormulaEvaluator()).RecalculateAllFormulas(workbook);
        var value = sheet.GetValue(target);
        return value is NumberValue n ? n.Value : throw new InvalidOperationException($"{formula} gave {value}");
    }

    public static AnalysisRangeData Columns(params double[][] columns)
    {
        var rows = columns.Max(c => c.Length);
        var numbers = new double?[rows, columns.Length];
        for (var c = 0; c < columns.Length; c++)
        for (var r = 0; r < columns[c].Length; r++)
            numbers[r, c] = columns[c][r];
        return AnalysisRangeData.FromNumbers(numbers);
    }

    public static AnalysisOutputGrid Grid(this AnalysisToolResult result)
    {
        if (!result.Success)
            throw new InvalidOperationException(result.ErrorMessage);
        return result.Output!;
    }

    public static string? TextAt(this AnalysisOutputGrid grid, int row, int col) =>
        grid[row, col].Kind == AnalysisOutputCellKind.Text ? grid[row, col].Text : null;

    public static double NumberAt(this AnalysisOutputGrid grid, int row, int col)
    {
        var cell = grid[row, col];
        if (cell.Kind != AnalysisOutputCellKind.Number)
            throw new InvalidOperationException($"R{row}C{col} is {cell.Kind} {cell.Text}");
        return cell.Number;
    }

    /// <summary>The label column of a table, top to bottom, with blanks as "".</summary>
    public static string[] Column(this AnalysisOutputGrid grid, int col, int fromRow = 0) =>
        Enumerable.Range(fromRow, grid.RowCount - fromRow).Select(r => grid.TextAt(r, col) ?? string.Empty).ToArray();

    /// <summary>Finds the row whose first column reads <paramref name="label"/>.</summary>
    public static int RowOf(this AnalysisOutputGrid grid, string label, int col = 0) =>
        Enumerable.Range(0, grid.RowCount).First(r => grid.TextAt(r, col) == label);
}
