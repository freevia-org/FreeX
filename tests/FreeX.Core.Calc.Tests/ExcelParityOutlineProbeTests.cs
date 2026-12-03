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

    [Fact]
    public void SecondNonReplacingSubtotalPassNestsLikeExcel()
    {
        var (_, sheet, ctx) = Load();
        new SubtotalCommand(sheet.Id, Range(sheet, 7, 3), 0, 1, 9).Apply(ctx).Success.Should().BeTrue();
        new SubtotalCommand(sheet.Id, Range(sheet, 11, 3), 0, 2, 3).Apply(ctx).Success.Should().BeTrue();
        Dump(sheet, 15, 3).Should().Be("r1 L1=Dept|Sales|Units ; r2 L4=East|10|1 ; r3 L4=East|20|2 ; r4 L3=East Count||=SUBTOTAL(3,C2:C3) ; r5 L2=East Total|=SUBTOTAL(9,B2:B3)| ; r6 L4=North|5|3 ; r7 L4=North|15|4 ; r8 L3=North Count||=SUBTOTAL(3,C6:C7) ; r9 L2=North Total|=SUBTOTAL(9,B6:B7)| ; r10 L4=West|30|5 ; r11 L4=West|40|6 ; r12 L3=West Count||=SUBTOTAL(3,C10:C11) ; r13 L2=West Total|=SUBTOTAL(9,B10:B11)| ; r14 L1=Grand Count||=SUBTOTAL(3,C2:C11) ; r15 L1=Grand Total|=SUBTOTAL(9,B2:B11)|");
    }

    private static (Sheet Sheet, ICommandContext Ctx) LoadThreeColumn(string[][] rows)
    {
        var (_, sheet, ctx) = TestWorkbookFixture.CreateContext("nested");
        for (var i = 0; i < rows.Length; i++)
            for (var j = 0; j < 3; j++)
            {
                var a = new CellAddress(sheet.Id, (uint)i + 1, (uint)j + 1);
                if (i > 0 && j == 2) sheet.SetCell(a, new NumberValue(double.Parse(rows[i][j], System.Globalization.CultureInfo.InvariantCulture)));
                else sheet.SetCell(a, new TextValue(rows[i][j]));
            }
        return (sheet, ctx);
    }

    [Fact]
    public void NestedFinerPassSplitsRunsAtEarlierSubtotalRowsLikeExcel()
    {
        var (sheet, ctx) = LoadThreeColumn([["Region", "Person", "Sales"], ["East", "Ann", "10"], ["East", "Ann", "20"], ["East", "Ann", "30"], ["West", "Carol", "40"], ["West", "Carol", "50"], ["West", "Carol", "60"]]);
        new SubtotalCommand(sheet.Id, Range(sheet, 7, 3), 0, 2, 9).Apply(ctx).Success.Should().BeTrue();
        new SubtotalCommand(sheet.Id, Range(sheet, 10, 3), 1, 2, 9).Apply(ctx).Success.Should().BeTrue();
        Dump(sheet, 13, 3).Should().Be("r1 L1=Region|Person|Sales ; r2 L4=East|Ann|10 ; r3 L4=East|Ann|20 ; r4 L4=East|Ann|30 ; r5 L3=|Ann Total|=SUBTOTAL(9,C2:C4) ; r6 L2=East Total||=SUBTOTAL(9,C2:C4) ; r7 L4=West|Carol|40 ; r8 L4=West|Carol|50 ; r9 L4=West|Carol|60 ; r10 L3=|Carol Total|=SUBTOTAL(9,C7:C9) ; r11 L2=West Total||=SUBTOTAL(9,C7:C9) ; r12 L1=Grand Total||=SUBTOTAL(9,C2:C9) ; r13 L1=||");
    }

    [Fact]
    public void NestedCoarserPassSubtotalsEachDetailRunAboveTheCityTotals()
    {
        var (sheet, ctx) = LoadThreeColumn([["Region", "City", "Amount"], ["East", "Boston", "10"], ["East", "Boston", "15"], ["East", "Springfield", "20"], ["West", "Denver", "25"], ["West", "Denver", "30"]]);
        new SubtotalCommand(sheet.Id, Range(sheet, 6, 3), 1, 2, 9).Apply(ctx).Success.Should().BeTrue();
        new SubtotalCommand(sheet.Id, Range(sheet, 10, 3), 0, 2, 9).Apply(ctx).Success.Should().BeTrue();
        Dump(sheet, 14, 3).Should().Be("r1 L1=Region|City|Amount ; r2 L4=East|Boston|10 ; r3 L4=East|Boston|15 ; r4 L3=East Total||=SUBTOTAL(9,C2:C3) ; r5 L2=|Boston Total|=SUBTOTAL(9,C2:C3) ; r6 L4=East|Springfield|20 ; r7 L3=East Total||=SUBTOTAL(9,C6:C6) ; r8 L2=|Springfield Total|=SUBTOTAL(9,C6:C6) ; r9 L4=West|Denver|25 ; r10 L4=West|Denver|30 ; r11 L3=West Total||=SUBTOTAL(9,C9:C10) ; r12 L2=|Denver Total|=SUBTOTAL(9,C9:C10) ; r13 L1=|Grand Total|=SUBTOTAL(9,C2:C10) ; r14 L1=||");
    }
}
