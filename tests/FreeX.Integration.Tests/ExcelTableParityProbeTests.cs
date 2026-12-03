using FluentAssertions;
using FreeX.Core.Calc;
using FreeX.Core.Commands;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Integration.Tests;

/// <summary>Table behaviours measured against real Excel through COM (Totals row defaults, calculated columns, Convert to Range).</summary>
public sealed class ExcelTableParityProbeTests
{
    private sealed class Ctx(Workbook wb) : ICommandContext
    {
        public Workbook Workbook { get; } = wb;
        public Sheet GetSheet(SheetId id) => Workbook.GetSheet(id)!;
    }

    private static (Workbook Wb, Sheet Sheet, Ctx Ctx, StructuredTableModel Table) Build(params object[][] rows)
    {
        var wb = new Workbook("t");
        var s = wb.AddSheet("Sheet1");
        var ctx = new Ctx(wb);
        for (var r = 0; r < rows.Length; r++)
            for (var c = 0; c < rows[r].Length; c++)
                s.SetCell(new CellAddress(s.Id, (uint)r + 1, (uint)c + 1), rows[r][c] switch
                {
                    double d => new NumberValue(d),
                    string t => new TextValue(t),
                    _ => BlankValue.Instance,
                });
        var range = new GridRange(new CellAddress(s.Id, 1, 1), new CellAddress(s.Id, (uint)rows.Length, (uint)rows[0].Length));
        new CreateStructuredTableCommand(s.Id, range, null, true).Apply(ctx).Success.Should().BeTrue();
        return (wb, s, ctx, s.StructuredTables[0]);
    }

    private static string? Formula(Sheet s, uint row, uint col) => s.GetCell(row, col)?.FormulaText;

    [Fact]
    public void ShowTotals_FirstTime_LabelsFirstColumnAndSumsNumericLastColumn()
    {
        var (_, s, ctx, t) = Build(["Region", "Amount", "Qty"], ["N", 10.0, 1.0], ["S", 20.0, 2.0]);
        new SetStructuredTableTotalsRowCommand(s.Id, t.Id, true).Apply(ctx).Success.Should().BeTrue();

        s.GetValue(4, 1).Should().Be(new TextValue("Total"));
        s.GetValue(4, 2).Should().Be(BlankValue.Instance);
        Formula(s, 4, 3).Should().Be("SUBTOTAL(109,[Qty])");
    }

    [Fact]
    public void ShowTotals_FirstTime_CountsTextLastColumn()
    {
        var (_, s, ctx, t) = Build(["H1", "H2"], [1.0, "a"], [2.0, "b"]);
        new SetStructuredTableTotalsRowCommand(s.Id, t.Id, true).Apply(ctx);

        s.GetValue(4, 1).Should().Be(new TextValue("Total"));
        Formula(s, 4, 2).Should().Be("SUBTOTAL(103,[H2])");
    }

    [Fact]
    public void ShowTotals_SingleColumnTable_HasOnlyTheFunction()
    {
        var (_, s, ctx, t) = Build(["H1"], [1.0], [2.0]);
        new SetStructuredTableTotalsRowCommand(s.Id, t.Id, true).Apply(ctx);

        Formula(s, 4, 1).Should().Be("SUBTOTAL(109,[H1])");
    }

    [Fact]
    public void EditingOneCellOfCalculatedColumn_RefillsWholeColumn()
    {
        var (wb, s, ctx, _) = Build(["Region", "Amount", "Qty"], ["N", 10.0, 1.0], ["S", 20.0, 2.0], ["E", 30.0, 3.0]);
        void Edit(uint r, uint c, Cell cell) =>
            new EditCellsCommand(s.Id, [(new CellAddress(s.Id, r, c), cell)]).Apply(ctx).Success.Should().BeTrue();
        Edit(1, 4, Cell.FromValue(new TextValue("Total")));
        Edit(2, 4, Cell.FromFormula("[@Amount]*[@Qty]"));
        Edit(3, 4, Cell.FromFormula("[@Amount]+[@Qty]"));

        new RecalcEngine(new DependencyGraph(), new FormulaEvaluator()).RecalculateAllFormulas(wb);
        s.GetValue(2, 4).Should().Be(new NumberValue(11));
        s.GetValue(3, 4).Should().Be(new NumberValue(22));
        s.GetValue(4, 4).Should().Be(new NumberValue(33));
    }

    [Fact]
    public void ConvertToRange_LowersBareTableName_ToDataBody()
    {
        var (_, s, ctx, t) = Build(["Region", "Amount", "Qty"], ["N", 10.0, 1.0], ["S", 20.0, 2.0], ["E", 30.0, 3.0]);
        s.SetFormula(new CellAddress(s.Id, 1, 6), "ROWS(Table1)");

        new ConvertStructuredTableToRangeCommand(s.Id, t.Id).Apply(ctx).Success.Should().BeTrue();

        Formula(s, 1, 6).Should().Be("ROWS(Sheet1!$A$2:$C$4)");
    }
}
