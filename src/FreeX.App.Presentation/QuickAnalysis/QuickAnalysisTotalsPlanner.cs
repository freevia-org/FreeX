using FreeX.Core.Model;

namespace FreeX.App.Presentation.QuickAnalysis;

public static class QuickAnalysisTotalsPlanner
{
    public const string PercentTotalNumberFormat = "0%";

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
                var destination = new CellAddress(range.Start.Sheet, destinationRow ?? range.End.Row + 1, col);
                edits.Add((destination, Cell.FromFormula(ColumnAggregateFormula(range, col, functionName))));
            }
            return edits;
        }

        return BuildAdjacentFormulaEdits(range, row => RowAggregateFormula(range, row, functionName));
    }

    public static IReadOnlyList<(CellAddress Address, Cell NewCell)> BuildPercentTotalEdits(GridRange range) =>
        BuildAdjacentFormulaEdits(range, row => PercentFormula(range, row));

    public static IReadOnlyList<(CellAddress Address, Cell NewCell)> BuildRunningTotalEdits(GridRange range) =>
        BuildAdjacentFormulaEdits(range, row => RunningFormula(range, row));

    /// <summary>Builds only the formula for a visible preview destination, using the insertion formulas.</summary>
    public static string? PreviewFormula(
        GridRange data, GridRange selection, CellAddress destination, QuickAnalysisCommandRoute route)
    {
        if (destination.Sheet != data.Start.Sheet)
            return null;
        if (route.TotalFormulaKind == QuickAnalysisTotalFormulaKind.Aggregate &&
            !string.IsNullOrWhiteSpace(route.TotalFunction) && route.TotalOrientation == QuickAnalysisTotalOrientation.Row)
        {
            return selection.End.Row < CellAddress.MaxRow && destination.Row == selection.End.Row + 1 &&
                   destination.Col >= data.Start.Col && destination.Col <= data.End.Col
                ? ColumnAggregateFormula(data, destination.Col, route.TotalFunction)
                : null;
        }

        if (data.End.Col >= CellAddress.MaxCol || destination.Col != data.End.Col + 1 ||
            destination.Row < data.Start.Row || destination.Row > data.End.Row)
            return null;

        return route.TotalFormulaKind switch
        {
            QuickAnalysisTotalFormulaKind.Aggregate when !string.IsNullOrWhiteSpace(route.TotalFunction) =>
                RowAggregateFormula(data, destination.Row, route.TotalFunction),
            QuickAnalysisTotalFormulaKind.PercentTotal => PercentFormula(data, destination.Row),
            QuickAnalysisTotalFormulaKind.RunningTotal => RunningFormula(data, destination.Row),
            _ => null
        };
    }

    private static string ColumnAggregateFormula(GridRange range, uint col, string functionName)
    {
        var start = new CellAddress(range.Start.Sheet, range.Start.Row, col);
        var end = new CellAddress(range.Start.Sheet, range.End.Row, col);
        return $"{functionName}({RelativeAddress(start)}:{RelativeAddress(end)})";
    }

    private static string RowAggregateFormula(GridRange range, uint row, string functionName) =>
        $"{functionName}({RowRangeReference(range, row)})";

    private static string PercentFormula(GridRange range, uint row) =>
        $"SUM({RowRangeReference(range, row)})/SUM({AbsoluteRangeReference(range)})";

    private static string RunningFormula(GridRange range, uint row) =>
        $"SUM({AbsoluteAddress(range.Start)}:{AbsoluteAddress(new CellAddress(range.Start.Sheet, row, range.End.Col))})";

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
