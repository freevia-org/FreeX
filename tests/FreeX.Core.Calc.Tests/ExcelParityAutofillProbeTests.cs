using System.Globalization;
using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Calc.Tests;

/// <summary>Fill-handle (Range.AutoFill) scenarios measured against real Excel via COM.</summary>
public sealed class ExcelParityAutofillProbeTests
{
    private static readonly IReadOnlyList<IReadOnlyList<string>> Lists = [["Low", "Medium", "High"]];

    private static string Show(ScalarValue v, Cell? cell) => cell is { HasFormula: true } ? "{" + cell.FormulaText + "}" : v switch
    {
        NumberValue n => Math.Round(n.Value, 6).ToString(CultureInfo.InvariantCulture),
        DateTimeValue d => DateTimeValue.FromDateTime(DateTime.FromOADate(d.Value)).Value is var _ ? DateTime.FromOADate(d.Value).ToString("M/d/yyyy", CultureInfo.InvariantCulture) : "",
        TextValue t => t.Value,
        BoolValue b => b.Value ? "TRUE" : "FALSE",
        _ => "",
    };

    private static void Seed(Sheet sheet, uint row, string seed)
    {
        var a = new CellAddress(sheet.Id, row, 3);
        if (seed.StartsWith("n:")) sheet.SetCell(a, new NumberValue(double.Parse(seed[2..], CultureInfo.InvariantCulture)));
        else if (seed.StartsWith("d:")) sheet.SetCell(a, new DateTimeValue(double.Parse(seed[2..], CultureInfo.InvariantCulture)));
        else if (seed.StartsWith("t:")) sheet.SetCell(a, new TextValue(seed[2..]));
        else if (seed.StartsWith("f:")) sheet.SetFormula(a, seed[3..]);
        else if (seed.Length > 0) sheet.SetCell(a, new TextValue(seed));
    }

    public static IEnumerable<object[]> Cases()
    {
        object[] C(string label, string[] seeds, string mode, int n, string dir, string expected) => [label, seeds, mode, n, dir, expected];
        yield return C("num 1,2", ["n:1", "n:2"], "default", 5, "down", "3 | 4 | 5 | 6 | 7");
        yield return C("num 1 default", ["n:1"], "default", 4, "down", "1 | 1 | 1 | 1");
        yield return C("num 1 series", ["n:1"], "series", 4, "down", "2 | 3 | 4 | 5");
        yield return C("num 1 copy", ["n:1"], "copy", 4, "down", "1 | 1 | 1 | 1");
        yield return C("num 1,2 copy", ["n:1", "n:2"], "copy", 5, "down", "1 | 2 | 1 | 2 | 1");
        yield return C("num 1,3,5", ["n:1", "n:3", "n:5"], "default", 4, "down", "7 | 9 | 11 | 13");
        yield return C("num 10,8", ["n:10", "n:8"], "default", 4, "down", "6 | 4 | 2 | 0");
        yield return C("num 1,2,4 trend", ["n:1", "n:2", "n:4"], "default", 4, "down", "5.333333 | 6.833333 | 8.333333 | 9.833333");
        yield return C("num 1.5,2", ["n:1.5", "n:2"], "default", 4, "down", "2.5 | 3 | 3.5 | 4");
        yield return C("num 5,5", ["n:5", "n:5"], "default", 3, "down", "5 | 5 | 5");
        yield return C("num 1,2 up", ["n:1", "n:2"], "default", 4, "up", "0 | -1 | -2 | -3");
        yield return C("num 3,4 up", ["n:3", "n:4"], "default", 4, "up", "2 | 1 | 0 | -1");
        yield return C("num 10 series up", ["n:10"], "series", 3, "up", "9 | 8 | 7");
        yield return C("num -1,-3", ["n:-1", "n:-3"], "default", 3, "down", "-5 | -7 | -9");
        yield return C("num 0.1,0.2", ["n:0.1", "n:0.2"], "default", 3, "down", "0.3 | 0.4 | 0.5");
        yield return C("num 100,200,300", ["n:100", "n:200", "n:300"], "default", 3, "down", "400 | 500 | 600");
        yield return C("date single default", ["d:45000"], "default", 3, "down", "3/16/2023 | 3/17/2023 | 3/18/2023");
        yield return C("date 2 weekly", ["d:45000", "d:45007"], "default", 3, "down", "3/29/2023 | 4/5/2023 | 4/12/2023");
        yield return C("date 2 monthly", ["d:45000", "d:45031"], "default", 3, "down", "5/15/2023 | 6/15/2023 | 7/15/2023");
        yield return C("date 2 days step 2", ["d:45000", "d:45002"], "default", 3, "down", "3/19/2023 | 3/21/2023 | 3/23/2023");
        yield return C("date single copy", ["d:45000"], "copy", 2, "down", "3/15/2023 | 3/15/2023");
        yield return C("text Item 1", ["Item 1"], "default", 3, "down", "Item 2 | Item 3 | Item 4");
        yield return C("text Item 1 copy", ["Item 1"], "copy", 3, "down", "Item 1 | Item 1 | Item 1");
        yield return C("text Item 1, Item 3", ["Item 1", "Item 3"], "default", 3, "down", "Item 5 | Item 7 | Item 9");
        yield return C("text Item 1,2 up", ["Item 1", "Item 2"], "default", 3, "up", "Item 0 | Item 1 | Item 2");
        yield return C("text Q1", ["Q1"], "default", 5, "down", "Q2 | Q3 | Q4 | Q1 | Q2");
        yield return C("text Qtr 4", ["Qtr 4"], "default", 3, "down", "Qtr 1 | Qtr 2 | Qtr 3");
        yield return C("text Jan", ["Jan"], "default", 12, "down", "Feb | Mar | Apr | May | Jun | Jul | Aug | Sep | Oct | Nov | Dec | Jan");
        yield return C("text January", ["January"], "default", 3, "down", "February | March | April");
        yield return C("text Mon", ["Mon"], "default", 8, "down", "Tue | Wed | Thu | Fri | Sat | Sun | Mon | Tue");
        yield return C("text Monday", ["Monday"], "default", 3, "down", "Tuesday | Wednesday | Thursday");
        yield return C("text Sun up", ["Sun"], "default", 3, "up", "Sat | Fri | Thu");
        yield return C("text jan lower", ["jan"], "default", 3, "down", "feb | mar | apr");
        yield return C("text JAN upper", ["JAN"], "default", 3, "down", "FEB | MAR | APR");
        yield return C("text Jan,Mar", ["Jan", "Mar"], "default", 4, "down", "May | Jul | Sep | Nov");
        yield return C("text Mon,Wed", ["Mon", "Wed"], "default", 3, "down", "Fri | Sun | Tue");
        yield return C("custom Low", ["Low"], "default", 4, "down", "Medium | High | Low | Medium");
        yield return C("custom Medium", ["Medium"], "default", 3, "down", "High | Low | Medium");
        yield return C("custom High,Low", ["High", "Low"], "default", 3, "down", "Medium | High | Low");
        yield return C("text 1st", ["1st"], "default", 3, "down", "2nd | 3rd | 4th");
        yield return C("text 2nd,3rd", ["2nd", "3rd"], "default", 3, "down", "4th | 5th | 6th");
        yield return C("text A1", ["A1"], "default", 3, "down", "A2 | A3 | A4");
        yield return C("text 1A", ["1A"], "default", 3, "down", "1A | 1A | 1A");
        yield return C("text Week 1", ["Week 1"], "default", 3, "down", "Week 2 | Week 3 | Week 4");
        yield return C("text x", ["x"], "default", 3, "down", "x | x | x");
        yield return C("text 007", ["t:007"], "default", 3, "down", "008 | 009 | 010");
        yield return C("text Item 09", ["Item 09"], "default", 3, "down", "Item 10 | Item 11 | Item 12");
        yield return C("text Item 99", ["Item 99"], "default", 3, "down", "Item 100 | Item 101 | Item 102");
        yield return C("text a1b2", ["a1b2"], "default", 3, "down", "a1b3 | a1b4 | a1b5");
        yield return C("text Item 1,5 interleaved", ["Item 1", "5"], "default", 3, "down", "Item 2 | 6 | Item 3");
        yield return C("text Item 1 series", ["Item 1"], "series", 3, "down", "Item 2 | Item 3 | Item 4");
        yield return C("text Jan series", ["Jan"], "series", 3, "down", "Feb | Mar | Apr");
        yield return C("text Jan copy", ["Jan"], "copy", 3, "down", "Jan | Jan | Jan");
        yield return C("formula relative", ["f:=B20+1"], "default", 3, "down", "{B21+1} | {B22+1} | {B23+1}");
        yield return C("formula absolute", ["f:=$B$20+1"], "default", 3, "down", "{$B$20+1} | {$B$20+1} | {$B$20+1}");
        yield return C("formula 2 seeds", ["f:=B20", "f:=B21*2"], "default", 4, "down", "{B22} | {B23*2} | {B24} | {B25*2}");
        yield return C("num + text pattern", ["n:1", "a"], "default", 4, "down", "2 | a | 3 | a");
        yield return C("num + blank", ["n:1", ""], "default", 3, "down", "2 |  | 3");
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void DragFillMatchesExcel(string label, string[] seeds, string mode, int n, string dir, string expected)
    {
        var (_, sheet, ctx) = TestWorkbookFixture.CreateContext("fill");
        const uint r0 = 20;
        for (var i = 0; i < seeds.Length; i++) Seed(sheet, r0 + (uint)i, seeds[i]);
        var k = (uint)seeds.Length;
        var source = new GridRange(new CellAddress(sheet.Id, r0, 3), new CellAddress(sheet.Id, r0 + k - 1, 3));
        var fill = dir == "down"
            ? new GridRange(new CellAddress(sheet.Id, r0 + k, 3), new CellAddress(sheet.Id, r0 + k - 1 + (uint)n, 3))
            : new GridRange(new CellAddress(sheet.Id, r0 - (uint)n, 3), new CellAddress(sheet.Id, r0 - 1, 3));
        var cmd = new AutofillCommand(sheet.Id, source, fill, customLists: Lists)
        {
            Mode = mode switch { "copy" => AutofillMode.CopyCells, "series" => AutofillMode.FillSeries, _ => AutofillMode.Default },
        };
        cmd.Apply(ctx).Success.Should().BeTrue(label);
        var rows = dir == "down"
            ? Enumerable.Range((int)(r0 + k), n)
            : Enumerable.Range((int)(r0 - 1), n).Select(i => i).Reverse().Reverse().Select((_, idx) => (int)(r0 - 1) - idx);
        var parts = rows.Select(r => Show(sheet.GetValue((uint)r, 3), sheet.GetCell((uint)r, 3)));
        string.Join(" | ", parts).Should().Be(expected, label);
    }
}
