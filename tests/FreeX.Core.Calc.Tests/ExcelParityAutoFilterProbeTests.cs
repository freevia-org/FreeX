using FluentAssertions;
using FreeX.Core.Calc;
using FreeX.Core.Commands;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Calc.Tests;

/// <summary>
/// Excel-COM-measured AutoFilter scenarios (data identical to the probe workbook: A=Name, B=Qty,
/// C=Date, D=Tag, rows 2..13). Expected visible rows were recorded from real Excel.
/// </summary>
public sealed class ExcelParityAutoFilterProbeTests
{
    private static readonly string?[] Names = ["Apple", "apricot", "Banana", null, "Cherry", "a*b", "?q", "avocado", "Blueberry", null, "Apple Pie", "10"];
    private static readonly double?[] Qty = [5, 3, 8, 2, null, 7, 1, 9, 4, 6, 3, 12];
    private static readonly double?[] Dates = [45000, 45010, 45020, null, 45030, 45040, 45050, 45060, 45070, 45080, 45090, 45100];
    private static readonly string[] Tags = ["x", "y", "x", "z", "y", "x", "z", "y", "x", "z", "y", "x"];

    private static (Workbook Wb, Sheet Sheet, ICommandContext Ctx, GridRange Range) Build()
    {
        var (wb, sheet, ctx) = TestWorkbookFixture.CreateContext("probe");
        var sid = sheet.Id;
        string[] headers = ["Name", "Qty", "Date", "Tag"];
        for (uint c = 0; c < 4; c++)
            sheet.SetCell(new CellAddress(sid, 1, c + 1), new TextValue(headers[c]));
        for (var i = 0; i < 12; i++)
        {
            var r = (uint)(i + 2);
            if (Names[i] is { } n) sheet.SetCell(new CellAddress(sid, r, 1), new TextValue(n));
            if (Qty[i] is { } q) sheet.SetCell(new CellAddress(sid, r, 2), new NumberValue(q));
            if (Dates[i] is { } d) sheet.SetCell(new CellAddress(sid, r, 3), new DateTimeValue(d));
            sheet.SetCell(new CellAddress(sid, r, 4), new TextValue(Tags[i]));
        }

        var red = new CellColor(255, 0, 0);
        var green = new CellColor(0, 255, 0);
        void Fill(uint r, CellColor color)
        {
            var st = CellStyle.Default.Clone();
            st.FillColor = color;
            sheet.GetCell(r, 4)!.StyleId = wb.RegisterStyle(st);
        }
        void Font(uint r, CellColor color)
        {
            var st = CellStyle.Default.Clone();
            st.FontColor = color;
            sheet.GetCell(r, 4)!.StyleId = wb.RegisterStyle(st);
        }
        Fill(2, red); Fill(4, red); Fill(6, green);
        Font(3, red); Font(5, red);
        return (wb, sheet, ctx, new GridRange(new CellAddress(sid, 1, 1), new CellAddress(sid, 13, 4)));
    }

    private static string Vis(Sheet sheet)
    {
        var rows = new List<uint>();
        for (uint r = 2; r <= 13; r++)
            if (!sheet.IsRowEffectivelyHidden(r)) rows.Add(r);
        return string.Join(",", rows);
    }

    private static void ApplyCriterion(ICommandContext ctx, Sheet sheet, GridRange range, uint col, string text)
    {
        if (text.StartsWith("list:", StringComparison.Ordinal))
        {
            new FilterCommand(sheet.Id, range, col, text[5..].Split('|')).Apply(ctx).Success.Should().BeTrue();
            return;
        }
        if (FilterInputParser.TryParseTopBottom(text, out var count, out var top, out var percent, out _))
        {
            (percent ? TopBottomFilterCommand.Percent(sheet.Id, range, col, count, top) : new TopBottomFilterCommand(sheet.Id, range, col, count, top)).Apply(ctx);
            return;
        }
        if (FilterInputParser.TryParseAverage(text, out var above))
        {
            new AverageFilterCommand(sheet.Id, range, col, above).Apply(ctx);
            return;
        }
        if (text == "fill:red") { new CellFillColorFilterCommand(sheet.Id, range, col, new CellColor(255, 0, 0)).Apply(ctx); return; }
        if (text == "fill:green") { new CellFillColorFilterCommand(sheet.Id, range, col, new CellColor(0, 255, 0)).Apply(ctx); return; }
        if (text == "font:red") { new CellFontColorFilterCommand(sheet.Id, range, col, new CellColor(255, 0, 0)).Apply(ctx); return; }
        FilterInputParser.TryParseCriterion(text, out var crit, out var err).Should().BeTrue(err);
        new FilterConditionCommand(sheet.Id, range, col, crit!).Apply(ctx).Success.Should().BeTrue();
    }

    public static IEnumerable<object[]> Cases()
    {
        object[] C(uint col, string crit, string expected) => [col, crit, expected];
        yield return C(0, "text=a*", "2,3,7,9,12");
        yield return C(0, "text=*an*", "4");
        yield return C(0, "text=?p*", "2,3,12");
        yield return C(0, "text<>*a*", "5,6,8,10,11,13");
        yield return C(0, "blank", "5,11");
        yield return C(0, "nonblank", "2,3,4,6,7,8,9,10,12,13");
        yield return C(0, @"text=a~*b", "7");
        yield return C(0, @"text=~?q", "8");
        yield return C(0, "text=apple", "2");
        yield return C(0, "text=10", "13");
        yield return C(0, "or:text=a*|text=b*", "2,3,4,7,9,10,12");
        yield return C(0, "and:text=a*|text=*e", "2,12");
        yield return C(1, ">3", "2,4,7,9,10,11,13");
        yield return C(1, "<=2", "5,8");
        yield return C(1, "=3", "3,12");
        yield return C(1, "<>5", "3,4,5,6,7,8,9,10,11,12,13");
        yield return C(1, "blank", "6");
        yield return C(1, "nonblank", "2,3,4,5,7,8,9,10,11,12,13");
        yield return C(1, "and:>2|<8", "2,3,7,10,11,12");
        yield return C(1, "or:<2|>9", "8,13");
        yield return C(1, "top:3", "4,9,13");
        yield return C(1, "bottom:2", "5,8");
        yield return C(1, "toppercent:25", "9,13");
        yield return C(1, "bottompercent:30", "3,5,8,12");
        yield return C(1, "top:1", "13");
        yield return C(1, "top:50", "2,3,4,5,7,8,9,10,11,12,13");
        yield return C(1, "aboveaverage", "4,7,9,11,13");
        yield return C(1, "belowaverage", "2,3,5,8,10,12");
        yield return C(2, ">45040", "8,9,10,11,12,13");
        yield return C(2, "and:>=45010|<=45050", "3,4,6,7,8");
        yield return C(2, "date=2023-03-15", "2");
        yield return C(2, "date>2023-03-15", "3,4,6,7,8,9,10,11,12,13");
        yield return C(2, "blank", "5");
        yield return C(2, "aboveaverage", "9,10,11,12,13");
        yield return C(3, "text=x", "2,4,7,10,13");
        yield return C(3, "text=X", "2,4,7,10,13");
        yield return C(3, "list:x|z", "2,4,5,7,8,10,11,13");
        yield return C(3, "fill:red", "2,4");
        yield return C(3, "fill:green", "6");
        yield return C(3, "font:red", "3,5");
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void AutoFilterColumnMatchesExcel(uint col, string criterion, string expected)
    {
        var (_, sheet, ctx, range) = Build();
        ApplyCriterion(ctx, sheet, range, col, criterion);
        Vis(sheet).Should().Be(expected);
    }

    [Fact]
    public void AutoFilterMultiColumnAnd()
    {
        var (_, sheet, ctx, range) = Build();
        ApplyCriterion(ctx, sheet, range, 3, "text=x");
        ApplyCriterion(ctx, sheet, range, 1, ">3");
        Vis(sheet).Should().Be("2,4,7,10,13");
        ApplyCriterion(ctx, sheet, range, 0, "text=a*");
        Vis(sheet).Should().Be("2,7");
    }

    [Fact]
    public void SubtotalAndAggregateVisibility()
    {
        var (wb, sheet, ctx, range) = Build();
        sheet.SetCell(new CellAddress(sheet.Id, 3, 2), new NumberValue(99));
        var engine = new RecalcEngine(new DependencyGraph(), new FormulaEvaluator());
        string[] formulas = ["SUBTOTAL(109,B2:B13)", "SUBTOTAL(9,B2:B13)", "SUBTOTAL(103,B2:B13)", "AGGREGATE(9,5,B2:B13)", "AGGREGATE(9,0,B2:B13)", "SUBTOTAL(101,B2:B13)", "AGGREGATE(1,5,B2:B13)", "SUBTOTAL(3,B2:B13)", "AGGREGATE(14,5,B2:B13,1)", "SUBTOTAL(104,B2:B13)"];
        for (var i = 0; i < formulas.Length; i++)
            sheet.SetFormula(new CellAddress(sheet.Id, (uint)i + 1, 6), formulas[i]);
        string Read()
        {
            engine.RecalculateAllFormulas(wb);
            return string.Join(" ", Enumerable.Range(1, 10).Select(r => sheet.GetValue((uint)r, 6) is NumberValue n ? Math.Round(n.Value, 6).ToString(System.Globalization.CultureInfo.InvariantCulture) : sheet.GetValue((uint)r, 6).ToString()));
        }
        Read().Should().Be("156 156 11 156 156 14.181818 14.181818 11 99 99");
        ApplyCriterion(ctx, sheet, range, 1, ">3");
        Read().Should().Be("150 150 8 150 156 18.75 18.75 8 99 99");
        sheet.HiddenRows.Add(4);
        Read().Should().Be("142 142 7 142 156 20.285714 20.285714 7 99 99");
    }
}
