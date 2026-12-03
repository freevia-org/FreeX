using FluentAssertions;
using FreeX.Core.Calc;
using FreeX.Core.Commands;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Calc.Tests;

/// <summary>Sort edge cases measured against real Excel via COM.</summary>
public sealed class ExcelParitySortProbeTests
{
    private static (Workbook Wb, Sheet Sheet, ICommandContext Ctx, RecalcEngine Engine) Make()
    {
        var (wb, sheet, ctx) = TestWorkbookFixture.CreateContext("sort");
        return (wb, sheet, ctx, new RecalcEngine(new DependencyGraph(), new FormulaEvaluator()));
    }

    private static void Put(Sheet sheet, uint row, uint col, object? v)
    {
        var a = new CellAddress(sheet.Id, row, col);
        switch (v)
        {
            case null: break;
            case double d: sheet.SetCell(a, new NumberValue(d)); break;
            case bool b: sheet.SetCell(a, new BoolValue(b)); break;
            case string s when s.StartsWith("=", StringComparison.Ordinal): sheet.SetFormula(a, s[1..]); break;
            case string s: sheet.SetCell(a, new TextValue(s)); break;
        }
    }

    private static void Column(Sheet sheet, uint col, params object?[] values)
    {
        for (var i = 0; i < values.Length; i++) Put(sheet, (uint)i + 1, col, values[i]);
    }

    private static string Show(Sheet sheet, uint r1, uint r2, uint c1, uint c2)
    {
        var rows = new List<string>();
        for (var r = r1; r <= r2; r++)
        {
            var cells = new List<string>();
            for (var c = c1; c <= c2; c++)
            {
                var cell = sheet.GetCell(r, c);
                if (cell is null) { cells.Add(""); continue; }
                cells.Add(cell.FormulaText is { Length: > 0 } f ? "=" + f : sheet.GetValue(r, c) switch
                {
                    NumberValue n => n.Value.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    TextValue t => t.Value,
                    BoolValue b => b.Value ? "TRUE" : "FALSE",
                    DateTimeValue d => d.Value.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    _ => "",
                });
            }
            rows.Add(string.Join("|", cells));
        }
        return string.Join(" ; ", rows);
    }

    private static void Sort(ICommandContext ctx, Sheet sheet, GridRange range, IReadOnlyList<SortKey> keys, SortOptions? options = null) =>
        new SortCommand(sheet.Id, range, keys, options).Apply(ctx).Success.Should().BeTrue();

    private static GridRange R(Sheet s, uint r1, uint c1, uint r2, uint c2) => new(new CellAddress(s.Id, r1, c1), new CellAddress(s.Id, r2, c2));

    [Theory]
    [InlineData(true, "-2 ; 1.5 ; 5 ;  ; A ; a ; b ; Z ; FALSE ; TRUE ; #N/A ; #DIV/0! ; ")]
    [InlineData(false, "#N/A ; #DIV/0! ; TRUE ; FALSE ; Z ; b ; A ; a ;  ; 5 ; 1.5 ; -2 ; ")]
    public void MixedTypeOrdering(bool ascending, string expected)
    {
        var (wb, sheet, ctx, engine) = Make();
        Column(sheet, 1, "H", "b", "A", 5.0, "a", -2.0, true, false, "=NA()", 1.5, "Z", null, "=1/0", "=\"\"");
        engine.RecalculateAllFormulas(wb);
        // Excel's "=NA()" / "=1/0" / ="" cells sort on their values, then keep their formulas.
        Sort(ctx, sheet, R(sheet, 2, 1, 14, 1), [new SortKey(0, ascending)]);
        var shown = new List<string>();
        for (uint r = 2; r <= 14; r++)
            shown.Add(sheet.GetValue(r, 1) switch
            {
                NumberValue n => n.Value.ToString(System.Globalization.CultureInfo.InvariantCulture),
                TextValue t => t.Value,
                BoolValue b => b.Value ? "TRUE" : "FALSE",
                ErrorValue e => e.Code,
                _ => "",
            });
        string.Join(" ; ", shown).Should().Be(expected);
    }

    [Fact]
    public void TextOrderingSymbols()
    {
        var (_, sheet, ctx, _) = Make();
        string[] vals = ["#t", "(p", "@s", "_x", "10", "1a", "-x", "a-b", "ab", "a b", "a_b", "Z", "z", "2", "a.b", "a,b", "apple", "Apple", "banana", "e", "f", "a+b", "a=b", "a/b", "a!b", "a$b", "a~b", "a^b", "a&b", "a;b", "a:b", "a|b", "a<b", "a?b", "a*b", "a[b"];
        // shuffled deterministic input
        var shuffled = vals;
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("H"));
        for (var i = 0; i < shuffled.Length; i++) sheet.SetCell(new CellAddress(sheet.Id, (uint)i + 2, 1), new TextValue(shuffled[i]));
        Sort(ctx, sheet, R(sheet, 2, 1, (uint)shuffled.Length + 1, 1), [new SortKey(0, true)]);
        Show(sheet, 2, (uint)shuffled.Length + 1, 1, 1).Should().Be(
            "#t ; (p ; @s ; _x ; 10 ; 1a ; 2 ; a b ; a!b ; a$b ; a&b ; a*b ; a,b ; a.b ; a/b ; a:b ; a;b ; a?b ; a[b ; a^b ; a_b ; a|b ; a~b ; a+b ; a<b ; a=b ; ab ; a-b ; apple ; Apple ; banana ; e ; f ; -x ; Z ; z");
    }

    [Fact]
    public void CaseSensitiveAscDesc()
    {
        var (_, sheet, ctx, _) = Make();
        Column(sheet, 1, "H", "apple", "Apple", "APPLE", "apple", "Banana", "banana", "aPPLE");
        Sort(ctx, sheet, R(sheet, 2, 1, 8, 1), [new SortKey(0, true)], new SortOptions(CaseSensitive: true));
        Show(sheet, 1, 8, 1, 1).Should().Be("H ; apple ; apple ; aPPLE ; Apple ; APPLE ; banana ; Banana");
        Sort(ctx, sheet, R(sheet, 2, 1, 8, 1), [new SortKey(0, false)], new SortOptions(CaseSensitive: true));
        Show(sheet, 1, 8, 1, 1).Should().Be("H ; Banana ; banana ; APPLE ; Apple ; aPPLE ; apple ; apple");
    }

    [Fact]
    public void MultiLevel()
    {
        var (_, sheet, ctx, _) = Make();
        Column(sheet, 1, "R", "E", "W", "E", "W", "N", "E", "N");
        Column(sheet, 2, "Q", 3.0, 1.0, 2.0, 1.0, 5.0, 3.0, 5.0);
        Column(sheet, 3, "V", 10.0, 20.0, 30.0, 40.0, 50.0, 60.0, 70.0);
        Sort(ctx, sheet, R(sheet, 2, 1, 8, 3), [new SortKey(0, true), new SortKey(1, false)]);
        Show(sheet, 1, 8, 1, 3).Should().Be("R|Q|V ; E|3|10 ; E|3|60 ; E|2|30 ; N|5|50 ; N|5|70 ; W|1|20 ; W|1|40");
    }

    [Fact]
    public void FormulasMoveLikeCopies()
    {
        var (_, sheet, ctx, _) = Make();
        Column(sheet, 1, "H", "c", "a", "b", "d");
        Column(sheet, 2, "N", 3.0, 1.0, 2.0, 4.0);
        Column(sheet, 3, "F", "=B2*2", "=B3*2", "=B2+B4", "=$B$2+B5");
        Column(sheet, 4, "G", "=B1", "=C2+1", "=SUM($B$2:B3)", "=A5&B5");
        Sort(ctx, sheet, R(sheet, 2, 1, 5, 4), [new SortKey(0, true)]);
        Show(sheet, 1, 5, 1, 4).Should().Be("H|N|F|G ; a|1|=B2*2|=C1+1 ; b|2|=B1+B3|=SUM($B$2:B2) ; c|3|=B4*2|=B3 ; d|4|=$B$2+B5|=A5&B5");
    }

    [Fact]
    public void LeftToRightWithFormulas()
    {
        var (_, sheet, ctx, _) = Make();
        Put(sheet, 1, 1, "c"); Put(sheet, 1, 2, "b"); Put(sheet, 1, 3, "a");
        Put(sheet, 2, 1, 3.0); Put(sheet, 2, 2, 2.0); Put(sheet, 2, 3, 1.0);
        Put(sheet, 3, 1, "=A2*2"); Put(sheet, 3, 2, "=B2*2"); Put(sheet, 3, 3, "=A3+1");
        Sort(ctx, sheet, R(sheet, 1, 1, 3, 3), [new SortKey(0, true)], new SortOptions(LeftToRight: true));
        Show(sheet, 1, 3, 1, 3).Should().Be("a|b|c ; 1|2|3 ; =#REF!+1|=B2*2|=C2*2");
    }

    [Fact]
    public void LeftToRightKeyRowDescending()
    {
        var (_, sheet, ctx, _) = Make();
        Put(sheet, 1, 2, "x"); Put(sheet, 1, 3, "y"); Put(sheet, 1, 4, "z");
        Put(sheet, 2, 2, 3.0); Put(sheet, 2, 3, 1.0); Put(sheet, 2, 4, 2.0);
        Sort(ctx, sheet, R(sheet, 1, 2, 2, 4), [new SortKey(1, false)], new SortOptions(LeftToRight: true));
        Show(sheet, 1, 2, 2, 4).Should().Be("x|z|y ; 3|2|1");
    }

    [Fact]
    public void CustomListAscDesc()
    {
        var (_, sheet, ctx, _) = Make();
        Column(sheet, 1, "H", "Low", "High", "Medium", "high", "Low", "Urgent");
        CustomSortOrder.TryParse("High,Medium,Low", out var order).Should().BeTrue();
        Sort(ctx, sheet, R(sheet, 2, 1, 7, 1), [new SortKey(0, true, SortOn.CellValues, null, order)]);
        Show(sheet, 1, 7, 1, 1).Should().Be("H ; High ; high ; Medium ; Low ; Low ; Urgent");
        Sort(ctx, sheet, R(sheet, 2, 1, 7, 1), [new SortKey(0, false, SortOn.CellValues, null, order)]);
        Show(sheet, 1, 7, 1, 1).Should().Be("H ; Urgent ; Low ; Low ; Medium ; High ; high");
    }

    [Fact]
    public void BlanksLastAndStable()
    {
        var (_, sheet, ctx, _) = Make();
        Column(sheet, 1, "H", 45010.0, null, 45000.0, 45010.0, null, 44000.0);
        Column(sheet, 2, "I", 1.0, 2.0, 3.0, 4.0, 5.0, 6.0);
        Sort(ctx, sheet, R(sheet, 2, 1, 7, 2), [new SortKey(0, true)]);
        Show(sheet, 2, 7, 1, 2).Should().Be("44000|6 ; 45000|3 ; 45010|1 ; 45010|4 ; |2 ; |5");
        Sort(ctx, sheet, R(sheet, 2, 1, 7, 2), [new SortKey(0, false)]);
        Show(sheet, 2, 7, 1, 2).Should().Be("45010|1 ; 45010|4 ; 45000|3 ; 44000|6 ; |2 ; |5");
    }
}
