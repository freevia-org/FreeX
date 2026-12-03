using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Calc.Tests;

/// <summary>Advanced Filter scenarios measured against real Excel (list A1:C10, criteria at F1).</summary>
public sealed class ExcelParityAdvancedFilterProbeTests
{
    private static readonly object?[][] Rows =
    [
        ["Name", "Qty", "Region"],
        ["Apple", 5.0, "East"],
        ["apricot", 3.0, "West"],
        ["Banana", 8.0, "East"],
        [null, 2.0, "East"],
        ["Cherry", 7.0, "North"],
        ["Apple Pie", 4.0, "East"],
        ["Apple", 5.0, "East"],
        ["Berry", 12.0, "West"],
        ["Gum", "n/a", "East"],
    ];

    private static (Workbook Wb, Sheet Sheet, ICommandContext Ctx) Build()
    {
        var (wb, sheet, ctx) = TestWorkbookFixture.CreateContext("adv");
        for (var i = 0; i < Rows.Length; i++)
            for (var j = 0; j < 3; j++)
                Set(sheet, (uint)i + 1, (uint)j + 1, Rows[i][j]);
        return (wb, sheet, ctx);
    }

    private static void Set(Sheet sheet, uint row, uint col, object? value)
    {
        var a = new CellAddress(sheet.Id, row, col);
        switch (value)
        {
            case null: break;
            case double d: sheet.SetCell(a, new NumberValue(d)); break;
            case string s when s.StartsWith("{f}", StringComparison.Ordinal): sheet.SetFormula(a, s[3..]); break;
            case string s: sheet.SetCell(a, new TextValue(s)); break;
        }
    }

    private static GridRange Crit(Sheet sheet, object?[][] crit)
    {
        for (var i = 0; i < crit.Length; i++)
            for (var j = 0; j < crit[i].Length; j++)
                Set(sheet, (uint)i + 1, (uint)j + 6, crit[i][j]);
        return new GridRange(new CellAddress(sheet.Id, 1, 6), new CellAddress(sheet.Id, (uint)crit.Length, (uint)(5 + crit[0].Length)));
    }

    public static IEnumerable<object[]> InPlaceCases()
    {
        object[] C(string label, object?[][] crit, bool unique, string expected) => [label, crit, unique, expected];
        yield return C("prefix a", [["Name"], ["a"]], false, "2,3,7,8");
        yield return C("=a exact", [["Name"], ["=a"]], false, "");
        yield return C("=apple", [["Name"], ["=apple"]], false, "2,8");
        yield return C("a*e", [["Name"], ["a*e"]], false, "2,7,8");
        yield return C("?pple", [["Name"], ["?pple"]], false, "2,7,8");
        yield return C("<>apple", [["Name"], ["<>apple"]], false, "3,4,5,6,7,9,10");
        yield return C("= blank", [["Name"], ["="]], false, "5");
        yield return C("<> nonblank", [["Name"], ["<>"]], false, "2,3,4,6,7,8,9,10");
        yield return C("qty >3", [["Qty"], [">3"]], false, "2,4,6,7,8,9");
        yield return C("qty >2 and <8", [["Qty", "Qty"], [">2", "<8"]], false, "2,3,6,7,8");
        yield return C("name a AND qty>3", [["Name", "Qty"], ["a", ">3"]], false, "2,7,8");
        yield return C("OR Apple|Banana", [["Name"], ["Apple"], ["Banana"]], false, "2,4,7,8");
        yield return C("East&>4 OR West&<5", [["Region", "Qty"], ["East", ">4"], ["West", "<5"]], false, "2,3,4,8");
        yield return C("computed >avg (label header)", [["calc"], ["{f}B2>AVERAGE($B$2:$B$10)"]], false, "4,6,9,10");
        yield return C("computed >avg (blank header)", [[null], ["{f}B2>AVERAGE($B$2:$B$10)"]], false, "4,6,9,10");
        yield return C("unknown header plain value", [["Foo"], ["x"]], false, "");
        yield return C("unknown header + name a", [["Name", "Foo"], ["a", "x"]], false, "");
        yield return C("wild *e implicit prefix", [["Name"], ["*e"]], false, "2,6,7,8,9");
        yield return C("wild =*e exact", [["Name"], ["=*e"]], false, "2,7,8");
        yield return C("wild =?pple exact", [["Name"], ["=?pple"]], false, "2,8");
        yield return C("<>a*", [["Name"], ["<>a*"]], false, "4,5,6,9,10");
        yield return C("<b", [["Name"], ["<b"]], false, "2,3,7,8");
        yield return C("qty 5 prefix text", [["Qty"], ["5"]], false, "2,8");
        yield return C("region <>East", [["Region"], ["<>East"]], false, "3,6,9");
        yield return C("region ea", [["Region"], ["ea"]], false, "2,4,5,7,8,10");
        yield return C("<> and a*", [["Name", "Name"], ["<>", "a*"]], false, "2,3,7,8");
        yield return C("blank criteria row", [["Name"], [null]], false, "2,3,4,5,6,7,8,9,10");
        yield return C("OR with blank row", [["Name"], ["Apple"], [null]], false, "2,3,4,5,6,7,8,9,10");
        yield return C("qty =5", [["Qty"], ["=5"]], false, "2,8");
        yield return C("qty 5 plain number", [["Qty"], [5.0]], false, "2,8");
        yield return C("qty n/a", [["Qty"], ["n/a"]], false, "10");
        yield return C("name >b", [["Name"], [">b"]], false, "4,6,9,10");
        yield return C("a* OR *e", [["Name"], ["a*"], ["*e"]], false, "2,3,6,7,8,9");
        yield return C("unique prefix a", [["Name"], ["a"]], true, "2,3,7");
        yield return C("unique all", [["Name"], [null]], true, "2,3,4,5,6,7,9,10");
        yield return C("region East", [["Region"], ["East"]], false, "2,4,5,7,8,10");
        yield return C("qty >=5", [["Qty"], [">=5"]], false, "2,4,6,8,9");
        yield return C("name APP case", [["Name"], ["APP"]], false, "2,7,8");
        yield return C("qty <>5", [["Qty"], ["<>5"]], false, "3,4,5,6,7,9,10");
        yield return C("qty <> blank", [["Qty"], ["<>"]], false, "2,3,4,5,6,7,8,9,10");
    }

    [Theory]
    [MemberData(nameof(InPlaceCases))]
    public void InPlaceMatchesExcel(string label, object?[][] crit, bool unique, string expected)
    {
        var (_, sheet, ctx) = Build();
        var criteria = Crit(sheet, crit);
        var list = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 10, 3));
        var outcome = new AdvancedFilterCommand(list, criteria, null, unique).Apply(ctx);
        outcome.Success.Should().BeTrue(label + ": " + outcome.ErrorMessage);
        var visible = new List<uint>();
        for (uint r = 2; r <= 10; r++)
            if (!sheet.FilterHiddenRows.Contains(r)) visible.Add(r);
        string.Join(",", visible).Should().Be(expected, label);
    }

    private static string Dump(Sheet sheet, uint firstRow, uint lastRow)
    {
        var o = new List<string>();
        for (var r = firstRow; r <= lastRow; r++)
        {
            var line = string.Join("|", Enumerable.Range(6, 5).Select(c => sheet.GetValue(r, (uint)c) switch
            {
                NumberValue n => n.Value.ToString(System.Globalization.CultureInfo.InvariantCulture),
                TextValue t => t.Value,
                _ => "",
            }));
            if (line != "||||") o.Add($"r{r}={line}");
        }
        return string.Join(" ; ", o);
    }

    public static IEnumerable<object[]> CopyCases()
    {
        object[] C(string label, object?[][] crit, bool unique, string dest, string[]? hdr, string expected) => [label, crit, unique, dest, hdr!, expected];
        yield return C("East all cols", [["Region"], ["East"]], false, "F12", null, "r12=Name|Qty|Region|| ; r13=Apple|5|East|| ; r14=Banana|8|East|| ; r15=|2|East|| ; r16=Apple Pie|4|East|| ; r17=Apple|5|East|| ; r18=Gum|n/a|East||");
        yield return C("East Name,Qty", [["Region"], ["East"]], false, "F12:G12", ["Name", "Qty"], "r12=Name|Qty||| ; r13=Apple|5||| ; r14=Banana|8||| ; r15=|2||| ; r16=Apple Pie|4||| ; r17=Apple|5||| ; r18=Gum|n/a|||");
        yield return C("East Qty,Name", [["Region"], ["East"]], false, "F12:G12", ["Qty", "Name"], "r12=Qty|Name||| ; r13=5|Apple||| ; r14=8|Banana||| ; r15=2|||| ; r16=4|Apple Pie||| ; r17=5|Apple||| ; r18=n/a|Gum|||");
        yield return C("unique a", [["Name"], ["a"]], true, "F12", null, "r12=Name|Qty|Region|| ; r13=Apple|5|East|| ; r14=apricot|3|West|| ; r15=Apple Pie|4|East||");
        yield return C("gt3", [["Qty"], [">3"]], false, "F12", null, "r12=Name|Qty|Region|| ; r13=Apple|5|East|| ; r14=Banana|8|East|| ; r15=Cherry|7|North|| ; r16=Apple Pie|4|East|| ; r17=Apple|5|East|| ; r18=Berry|12|West||");
        yield return C("no match", [["Qty"], [">100"]], false, "F12", null, "r12=Name|Qty|Region||");
        yield return C("no match with hdr", [["Qty"], [">100"]], false, "F12:G12", ["Name", "Qty"], "r12=Name|Qty|||");
    }

    [Theory]
    [MemberData(nameof(CopyCases))]
    public void CopyToMatchesExcel(string label, object?[][] crit, bool unique, string dest, string[]? hdr, string expected)
    {
        var (_, sheet, ctx) = Build();
        var criteria = Crit(sheet, crit);
        var list = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 10, 3));
        dest.Should().StartWith("F12");
        CellAddress copyTo = new(sheet.Id, 12, 6);
        GridRange? copyRange = null;
        if (hdr is not null)
        {
            for (var k = 0; k < hdr.Length; k++)
                Set(sheet, 12, (uint)(6 + k), hdr[k]);
            copyRange = new GridRange(copyTo, new CellAddress(sheet.Id, 12, (uint)(5 + hdr.Length)));
        }
        var outcome = new AdvancedFilterCommand(list, criteria, copyTo, unique, copyRange).Apply(ctx);
        outcome.Success.Should().BeTrue(label + ": " + outcome.ErrorMessage);
        Dump(sheet, 12, 24).Should().Be(expected, label);
    }
}
