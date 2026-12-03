using FluentAssertions;
using FreeX.Core.Calc;
using FreeX.Core.Commands;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Calc.Tests;

/// <summary>Legacy (Ctrl+Shift+Enter) array formula guards measured against real Excel via COM.</summary>
public sealed class ExcelParityArrayFormulaProbeTests
{
    private static (Workbook Wb, Sheet Sheet, ICommandContext Ctx) Fresh()
    {
        var (wb, sheet, ctx) = TestWorkbookFixture.CreateContext("arr");
        for (uint r = 1; r <= 3; r++) sheet.SetCell(new CellAddress(sheet.Id, r, 4), new NumberValue(r));
        var anchor = new CellAddress(sheet.Id, 1, 1);
        var cell = Cell.FromFormula("D1:D3*2");
        cell.LegacyArrayRows = 3;
        cell.LegacyArrayCols = 1;
        sheet.SetCell(anchor, cell);
        sheet.SetSpillRange(anchor, new RangeValue(new ScalarValue[3, 1] { { new NumberValue(2) }, { new NumberValue(4) }, { new NumberValue(6) } }));
        return (wb, sheet, ctx);
    }

    private static CellAddress A(Sheet s, uint row, uint col = 1) => new(s.Id, row, col);

    private static GridRange R(Sheet s, uint r1, uint c1, uint r2, uint c2) => new(A(s, r1, c1), A(s, r2, c2));

    public static IEnumerable<object[]> Cases()
    {
        object[] C(string label, bool rejected) => [label, rejected];
        yield return C("edit member", true);
        yield return C("edit anchor", true);
        yield return C("clear member", true);
        yield return C("clear partial A1:A2", true);
        yield return C("clear whole", false);
        yield return C("clear superset A1:B3", false);
        yield return C("insert row inside", true);
        yield return C("insert row above", false);
        yield return C("insert row below", false);
        yield return C("delete row inside", true);
        yield return C("delete whole rows", false);
        yield return C("delete cells shift up member", true);
        yield return C("sort partial", true);
        yield return C("paste into member", true);
        yield return C("autofill from member", true);
        yield return C("merge over", true);
        yield return C("cut member", true);
        yield return C("cut whole", false);
        yield return C("write beside", false);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void GuardMatchesExcel(string label, bool rejected)
    {
        var (_, sheet, ctx) = Fresh();
        IWorkbookCommand command = label switch
        {
            "edit member" => new EditCellsCommand(sheet.Id, A(sheet, 2), new NumberValue(9)),
            "edit anchor" => new EditCellsCommand(sheet.Id, A(sheet, 1), new NumberValue(9)),
            "clear member" => new ClearContentsCommand(sheet.Id, R(sheet, 2, 1, 2, 1)),
            "clear partial A1:A2" => new ClearContentsCommand(sheet.Id, R(sheet, 1, 1, 2, 1)),
            "clear whole" => new ClearContentsCommand(sheet.Id, R(sheet, 1, 1, 3, 1)),
            "clear superset A1:B3" => new ClearContentsCommand(sheet.Id, R(sheet, 1, 1, 3, 2)),
            "insert row inside" => new InsertRowsCommand(sheet.Id, 2),
            "insert row above" => new InsertRowsCommand(sheet.Id, 1),
            "insert row below" => new InsertRowsCommand(sheet.Id, 4),
            "delete row inside" => new DeleteRowsCommand(sheet.Id, 2),
            "delete whole rows" => new DeleteRowsCommand(sheet.Id, 1, 3),
            "delete cells shift up member" => new DeleteCellsCommand(sheet.Id, R(sheet, 2, 1, 2, 1), DeleteCellsShiftDirection.Up),
            "sort partial" => new SortCommand(sheet.Id, R(sheet, 1, 1, 2, 1), 0, true),
            "paste into member" => new PasteCellsCommand(sheet.Id, [(A(sheet, 2), Cell.FromValue(new NumberValue(1)))]),
            "autofill from member" => new AutofillCommand(sheet.Id, R(sheet, 2, 1, 2, 1), R(sheet, 3, 1, 4, 1)),
            "merge over" => new MergeCellsCommand(sheet.Id, R(sheet, 1, 1, 1, 2)),
            "cut member" => new MoveRangeCommand(sheet.Id, R(sheet, 2, 1, 2, 1), A(sheet, 1, 6)),
            "cut whole" => new MoveRangeCommand(sheet.Id, R(sheet, 1, 1, 3, 1), A(sheet, 1, 6)),
            "write beside" => new EditCellsCommand(sheet.Id, A(sheet, 2, 2), new NumberValue(1)),
            _ => throw new InvalidOperationException(label),
        };
        var outcome = command.Apply(ctx);
        (!outcome.Success).Should().Be(rejected, label + " -> " + outcome.ErrorMessage);
    }
}
