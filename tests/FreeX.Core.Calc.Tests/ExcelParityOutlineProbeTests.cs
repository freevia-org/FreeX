using FluentAssertions;
using FreeX.Core.Calc;
using FreeX.Core.Commands;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Calc.Tests;

/// <summary>Data > Subtotal and Group/Outline scenarios measured against real Excel via COM.</summary>
public sealed class ExcelParityOutlineProbeTests
{
    private static (Workbook Wb, Sheet Sheet, ICommandContext Ctx) Load()
    {
        var (wb, sheet, ctx) = TestWorkbookFixture.CreateContext("outline");
        string[] depts = ["Dept", "East", "East", "North", "North", "West", "West"];
        double[] sales = [0, 10, 20, 5, 15, 30, 40];
        for (var i = 0; i < 7; i++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, (uint)i + 1, 1), new TextValue(depts[i]));
            if (i == 0)
            {
                sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Sales"));
                sheet.SetCell(new CellAddress(sheet.Id, 1, 3), new TextValue("Units"));
            }
            else
            {
                sheet.SetCell(new CellAddress(sheet.Id, (uint)i + 1, 2), new NumberValue(sales[i]));
                sheet.SetCell(new CellAddress(sheet.Id, (uint)i + 1, 3), new NumberValue(i));
            }
        }
        return (wb, sheet, ctx);
    }

    private static string Dump(Sheet sheet, uint last, uint cols)
    {
        var rows = new List<string>();
        for (uint r = 1; r <= last; r++)
        {
            var cells = new List<string>();
            for (uint c = 1; c <= cols; c++)
            {
                var cell = sheet.GetCell(r, c);
                cells.Add(cell is null ? "" : cell.FormulaText is { Length: > 0 } f ? "=" + f : sheet.GetValue(r, c) switch
                {
                    NumberValue n => n.Value.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    TextValue t => t.Value,
                    _ => "",
                });
            }
            var level = (sheet.RowOutlineLevels.TryGetValue(r, out var l) ? l : 0) + 1;
            var hidden = sheet.IsRowEffectivelyHidden(r) ? "H" : "";
            rows.Add($"r{r} L{level}{hidden}={string.Join("|", cells)}");
        }
        return string.Join(" ; ", rows);
    }

    private static GridRange Range(Sheet s, uint r2, uint c2) => new(new CellAddress(s.Id, 1, 1), new CellAddress(s.Id, r2, c2));

    private const string SumSales = "r1 L1=Dept|Sales|Units ; r2 L3=East|10|1 ; r3 L3=East|20|2 ; r4 L2=East Total|=SUBTOTAL(9,B2:B3)| ; r5 L3=North|5|3 ; r6 L3=North|15|4 ; r7 L2=North Total|=SUBTOTAL(9,B5:B6)| ; r8 L3=West|30|5 ; r9 L3=West|40|6 ; r10 L2=West Total|=SUBTOTAL(9,B8:B9)| ; r11 L1=Grand Total|=SUBTOTAL(9,B2:B9)|";

    [Fact]
    public void SubtotalSumMatchesExcel()
    {
        var (_, sheet, ctx) = Load();
        new SubtotalCommand(sheet.Id, Range(sheet, 7, 3), 0, 1, 9).Apply(ctx).Success.Should().BeTrue();
        Dump(sheet, 11, 3).Should().Be(SumSales);
    }

    [Fact]
    public void SubtotalTwoColumns()
    {
        var (_, sheet, ctx) = Load();
        new SubtotalCommand(sheet.Id, Range(sheet, 7, 3), 0, [1u, 2u], 9).Apply(ctx).Success.Should().BeTrue();
        Dump(sheet, 11, 3).Should().Be("r1 L1=Dept|Sales|Units ; r2 L3=East|10|1 ; r3 L3=East|20|2 ; r4 L2=East Total|=SUBTOTAL(9,B2:B3)|=SUBTOTAL(9,C2:C3) ; r5 L3=North|5|3 ; r6 L3=North|15|4 ; r7 L2=North Total|=SUBTOTAL(9,B5:B6)|=SUBTOTAL(9,C5:C6) ; r8 L3=West|30|5 ; r9 L3=West|40|6 ; r10 L2=West Total|=SUBTOTAL(9,B8:B9)|=SUBTOTAL(9,C8:C9) ; r11 L1=Grand Total|=SUBTOTAL(9,B2:B9)|=SUBTOTAL(9,C2:C9)");
    }

    [Theory]
    [InlineData(3, "Count")]
    [InlineData(1, "Average")]
    [InlineData(4, "Max")]
    [InlineData(5, "Min")]
    [InlineData(2, "Count")]
    public void SubtotalFunctionLabels(int fn, string label)
    {
        var (_, sheet, ctx) = Load();
        new SubtotalCommand(sheet.Id, Range(sheet, 7, 3), 0, 1, fn).Apply(ctx).Success.Should().BeTrue();
        var d = Dump(sheet, 11, 3);
        d.Should().Contain($"East {label}|=SUBTOTAL({fn},B2:B3)|");
        d.Should().Contain($"Grand {label}|=SUBTOTAL({fn},B2:B9)|");
    }

    [Fact]
    public void SubtotalSummaryAbove()
    {
        var (_, sheet, ctx) = Load();
        new SubtotalCommand(sheet.Id, Range(sheet, 7, 3), 0, 1, 9, false, summaryBelowData: false).Apply(ctx).Success.Should().BeTrue();
        Dump(sheet, 11, 3).Should().Be("r1 L1=Dept|Sales|Units ; r2 L1=Grand Total|=SUBTOTAL(9,B4:B11)| ; r3 L2=East Total|=SUBTOTAL(9,B4:B5)| ; r4 L3=East|10|1 ; r5 L3=East|20|2 ; r6 L2=North Total|=SUBTOTAL(9,B7:B8)| ; r7 L3=North|5|3 ; r8 L3=North|15|4 ; r9 L2=West Total|=SUBTOTAL(9,B10:B11)| ; r10 L3=West|30|5 ; r11 L3=West|40|6");
        sheet.OutlineSummaryBelow.Should().BeFalse();
    }

    [Fact]
    public void SubtotalPartialRange()
    {
        var (_, sheet, ctx) = Load();
        var range = new GridRange(new CellAddress(sheet.Id, 3, 1), new CellAddress(sheet.Id, 6, 3));
        new SubtotalCommand(sheet.Id, range, 0, 1, 9).Apply(ctx).Success.Should().BeTrue();
        // Excel treats A3:C6 as a list whose first row (East 20) is the header row.
        Dump(sheet, 10, 3).Should().Be("r1 L1=Dept|Sales|Units ; r2 L1=East|10|1 ; r3 L1=East|20|2 ; r4 L3=North|5|3 ; r5 L3=North|15|4 ; r6 L2=North Total|=SUBTOTAL(9,B4:B5)| ; r7 L3=West|30|5 ; r8 L2=West Total|=SUBTOTAL(9,B7:B7)| ; r9 L1=Grand Total|=SUBTOTAL(9,B4:B7)| ; r10 L1=West|40|6");
    }

    [Fact]
    public void RemoveSubtotalsRestoresData()
    {
        var (_, sheet, ctx) = Load();
        new SubtotalCommand(sheet.Id, Range(sheet, 7, 3), 0, 1, 9).Apply(ctx).Success.Should().BeTrue();
        new RemoveSubtotalRowsCommand(sheet.Id, Range(sheet, 11, 3)).Apply(ctx).Success.Should().BeTrue();
        Dump(sheet, 8, 3).Should().Be("r1 L1=Dept|Sales|Units ; r2 L1=East|10|1 ; r3 L1=East|20|2 ; r4 L1=North|5|3 ; r5 L1=North|15|4 ; r6 L1=West|30|5 ; r7 L1=West|40|6 ; r8 L1=||");
    }

    [Fact]
    public void ShowLevelsCollapsesDetail()
    {
        var (wb, sheet, ctx) = Load();
        new SubtotalCommand(sheet.Id, Range(sheet, 7, 3), 0, 1, 9).Apply(ctx).Success.Should().BeTrue();
        new CollapseRowGroupCommand(sheet.Id, 1).Apply(ctx).Success.Should().BeTrue();
        var d = Dump(sheet, 11, 3);
        d.Should().Contain("r2 L3H=East").And.Contain("r4 L2H=East Total").And.Contain("r11 L1=Grand Total");
    }

    [Fact]
    public void SubtotalAndAggregateTreatCollapsedGroupRowsAsHidden()
    {
        var (wb, sheet, ctx) = TestWorkbookFixture.CreateContext("collapsed");
        for (uint i = 1; i <= 10; i++) sheet.SetCell(new CellAddress(sheet.Id, i, 1), new NumberValue(i));
        string[] f = ["SUBTOTAL(9,A1:A10)", "SUBTOTAL(109,A1:A10)", "SUBTOTAL(103,A1:A10)", "AGGREGATE(9,5,A1:A10)", "AGGREGATE(9,0,A1:A10)", "SUBTOTAL(3,A1:A10)"];
        for (var i = 0; i < f.Length; i++) sheet.SetFormula(new CellAddress(sheet.Id, (uint)i + 1, 3), f[i]);
        new GroupRowsCommand(sheet.Id, 3, 5, 1, preserveExistingHierarchy: true).Apply(ctx);
        new CollapseRowGroupCommand(sheet.Id, 1).Apply(ctx);
        var engine = new RecalcEngine(new DependencyGraph(), new FormulaEvaluator());
        engine.RecalculateAllFormulas(wb);
        string.Join(" ", Enumerable.Range(1, 6).Select(r => ((NumberValue)sheet.GetValue((uint)r, 3)).Value)).Should().Be("55 43 7 43 55 10");
    }
}
