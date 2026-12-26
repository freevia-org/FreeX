using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

/// <summary>Replace behaviours pinned against real Excel (Range.Replace via COM).</summary>
public class FindReplaceExcelParityTests
{
    [Fact]
    public void FormatOnlyReplaceAll_PreservesFormulaAndSupportsUndo()
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        var address = new CellAddress(sheet.Id, 1, 1);
        sheet.SetFormula(address, "1+1.23456789");
        var cell = sheet.GetCell(address)!;
        cell.Value = new NumberValue(2.23456789);
        cell.StyleId = workbook.RegisterStyle(new CellStyle { Bold = true, NumberFormat = "0.00" });
        var originalStyle = cell.StyleId;
        var bus = new CommandBus(_ => new TestCommandContext(workbook));

        var result = FindReplaceService.TryReplaceAll(workbook, bus, "", "",
            new FindOptions(RequiredFormat: new StyleDiff(Bold: true)),
            replacementFormat: new StyleDiff(FillColor: new CellColor(255, 0, 0)));

        result.Failure.Should().BeNull();
        result.ReplacedCount.Should().Be(1);
        sheet.GetCell(address)!.FormulaText.Should().Be("1+1.23456789");
        sheet.GetCell(address)!.Value.Should().Be(new NumberValue(2.23456789));
        workbook.GetStyle(sheet.GetCell(address)!.StyleId).FillColor.Should().Be(new CellColor(255, 0, 0));
        bus.Undo(workbook.Id).Success.Should().BeTrue();
        sheet.GetCell(address)!.StyleId.Should().Be(originalStyle);
        sheet.GetCell(address)!.FormulaText.Should().Be("1+1.23456789");
        sheet.GetCell(address)!.Value.Should().Be(new NumberValue(2.23456789));
    }

    private static string ReplaceInText(string cellText, string find, string replace, bool whole = false)
    {
        var wb = new Workbook("t");
        var sheet = wb.AddSheet("S");
        var addr = new CellAddress(sheet.Id, 1, 1);
        sheet.SetCell(addr, new TextValue(cellText));
        var bus = new CommandBus(_ => new TestCommandContext(wb));
        FindReplaceService.ReplaceAll(wb, bus, find, replace,
            new FindOptions(Within: FindWithin.Sheet, CurrentSheetId: sheet.Id, LookIn: FindLookIn.Formulas), false, whole);
        return sheet.GetValue(addr) is TextValue text ? text.Value : sheet.GetValue(addr).ToString()!;
    }

    [Theory]
    [InlineData("Apple pie", "*e", "Q", "QQ")]
    [InlineData("aXbXb", "a*b", "<>", "<>Xb")]
    [InlineData("abcabc", "a*b", "<>", "<>c<>c")]
    [InlineData("banana", "b?n*a", "N", "Nna")]
    [InlineData("pineapple", "a*e", "!", "pine!")]
    [InlineData("banana", "*b*", "<>", "<>")]
    [InlineData("apples", "a*", "Q", "Q")]
    [InlineData("foo bar", "a*", "Q", "foo bQ")]
    public void Wildcard_star_takes_the_shortest_span_unless_it_ends_the_pattern(string text, string find, string replace, string expected) =>
        ReplaceInText(text, find, replace).Should().Be(expected);

    [Fact]
    public void A_tilde_that_escapes_nothing_matches_nothing() =>
        ReplaceInText("x~y", "~", "T").Should().Be("x~y");

    [Theory]
    [InlineData("x~y", "~", "x~y")]
    [InlineData("a~a", "~a", "T~T")]
    [InlineData("a~a", "a~", "T~T")]
    [InlineData("a~a", "~~", "aTa")]
    public void Replace_tilde_escapes_follow_Excel_find_replace_rules(string text, string find, string expected) =>
        ReplaceInText(text, find, "T").Should().Be(expected);

    [Fact]
    public void A_lone_tilde_does_not_replace_a_whole_cell() =>
        ReplaceInText("x~y", "~", "T", whole: true).Should().Be("x~y");

    [Fact]
    public void Escaped_wildcards_still_match_literally() =>
        ReplaceInText("a*b a?b", "a~*b", "#").Should().Be("# a?b");

    [Fact]
    public void Percent_constants_are_replaced_in_the_text_as_entered()
    {
        var wb = new Workbook("t");
        var sheet = wb.AddSheet("S");
        var addr = new CellAddress(sheet.Id, 1, 1);
        sheet.SetCell(addr, new NumberValue(0.5));
        sheet.GetCell(addr)!.StyleId = wb.RegisterStyle(new CellStyle { NumberFormat = "0%" });
        var bus = new CommandBus(_ => new TestCommandContext(wb));

        FindReplaceService.ReplaceAll(wb, bus, "50", "7",
            new FindOptions(Within: FindWithin.Sheet, CurrentSheetId: sheet.Id, LookIn: FindLookIn.Formulas));

        sheet.GetValue(addr).Should().BeOfType<NumberValue>().Which.Value.Should().BeApproximately(0.07, 1e-12);
    }

    [Fact]
    public void LookInFormulas_MatchesDateCellsByFormulaBarDateText()
    {
        var wb = new Workbook("t");
        var sheet = wb.AddSheet("S");
        var ctx = new TestCommandContext(wb);
        var addr = new CellAddress(sheet.Id, 1, 1);
        sheet.SetCell(addr, new NumberValue(45000));
        new ApplyStyleCommand(sheet.Id, new GridRange(addr, addr), new StyleDiff(NumberFormat: "yyyy-mm-dd")).Apply(ctx);
        var options = new FindOptions(Within: FindWithin.Sheet, CurrentSheetId: sheet.Id, LookIn: FindLookIn.Formulas);

        // Excel matches the formula-bar text "3/15/2023", never the stored serial 45000.
        FindReplaceService.Find(wb, "2023", options).Should().ContainSingle();
        FindReplaceService.Find(wb, "3/15", options).Should().ContainSingle();
        FindReplaceService.Find(wb, "45000", options).Should().BeEmpty();
    }
}
