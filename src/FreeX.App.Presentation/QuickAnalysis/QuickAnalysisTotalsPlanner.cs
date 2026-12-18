using FreeX.Core.Model;

namespace FreeX.App.Presentation.QuickAnalysis;

public static class QuickAnalysisTotalsPlanner
{
    public static IReadOnlyList<(CellAddress Address, Cell NewCell)> BuildAggregateEdits(
        GridRange range,
        string functionName,
        QuickAnalysisTotalOrientation orientation = QuickAnalysisTotalOrientation.Column,
        uint? destinationRow = null)
    {
        if (orientation == QuickAnalysisTotalOrientation.Row)
        {
            if (range.End.Row >= CellAddress.MaxRow || destinationRow > CellAddress.MaxRow)
                return [];

            var edits = new List<(CellAddress Address, Cell NewCell)>();
            for (var col = range.Start.Col; col <= range.End.Col; col++)
            {
                var start = new CellAddress(range.Start.Sheet, range.Start.Row, col);
                var end = new CellAddress(range.Start.Sheet, range.End.Row, col);
                var destination = new CellAddress(range.Start.Sheet, destinationRow ?? range.End.Row + 1, col);
                edits.Add((destination, Cell.FromFormula($"{functionName}({RelativeAddress(start)}:{RelativeAddress(end)})")));
            }
            return edits;
        }

        return BuildAdjacentFormulaEdits(range, row => $"{functionName}({RowRangeReference(range, row)})");
    }

    public static IReadOnlyList<(CellAddress Address, Cell NewCell)> BuildPercentTotalEdits(GridRange range)
    {
        var denominator = AbsoluteRangeReference(range);
        return BuildAdjacentFormulaEdits(
            range,
            row =>
            {
                var rowRange = RowRangeReference(range, row);
                return $"SUM({rowRange})/SUM({denominator})";
            });
    }

    public static IReadOnlyList<(CellAddress Address, Cell NewCell)> BuildRunningTotalEdits(GridRange range) =>
        BuildAdjacentFormulaEdits(
            range,
            row => $"SUM({AbsoluteAddress(range.Start)}:{AbsoluteAddress(new CellAddress(range.Start.Sheet, row, range.End.Col))})");

    private static IReadOnlyList<(CellAddress Address, Cell NewCell)> BuildAdjacentFormulaEdits(
        GridRange range,
        Func<uint, string> formulaForRow)
    {
        if (range.End.Col >= CellAddress.MaxCol)
            return [];

        var edits = new List<(CellAddress Address, Cell NewCell)>();
        var targetCol = range.End.Col + 1;
        for (var row = range.Start.Row; row <= range.End.Row; row++)
        {
            var address = new CellAddress(range.Start.Sheet, row, targetCol);
            edits.Add((address, Cell.FromFormula(formulaForRow(row))));
        }

        return edits;
    }

    private static string RowRangeReference(GridRange range, uint row)
    {
        var start = new CellAddress(range.Start.Sheet, row, range.Start.Col);
        var end = new CellAddress(range.Start.Sheet, row, range.End.Col);
        return $"{RelativeAddress(start)}:{RelativeAddress(end)}";
    }

    private static string AbsoluteRangeReference(GridRange range) =>
        $"{AbsoluteAddress(range.Start)}:{AbsoluteAddress(range.End)}";

    private static string RelativeAddress(CellAddress address) =>
        $"{CellAddress.NumberToColumnName(address.Col)}{address.Row}";

    private static string AbsoluteAddress(CellAddress address) =>
        $"${CellAddress.NumberToColumnName(address.Col)}${address.Row}";
}
