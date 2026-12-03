using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Calc.Tests;

/// <summary>Hyperlink behaviours measured against real Excel via COM (and the saved sheet XML).</summary>
public sealed class ExcelParityHyperlinkProbeTests
{
    private static (Workbook Wb, Sheet Sheet, ICommandContext Ctx) Make()
    {
        var (wb, sheet, ctx) = TestWorkbookFixture.CreateContext("hl");
        return (wb, sheet, ctx);
    }

    private static CellAddress A(Sheet s, uint row, uint col = 1) => new(s.Id, row, col);

    private static void AddLink(Sheet sheet, ICommandContext ctx, uint row, string target, string text) =>
        new SetHyperlinkCommand(sheet.Id, A(sheet, row), target, text).Apply(ctx).Success.Should().BeTrue();

    private static bool IsLinkStyled(Workbook wb, Sheet sheet, uint row) =>
        wb.GetStyle(sheet.GetCell(row, 1)!.StyleId).Underline;

    [Fact]
    public void ClearContentsRemovesTheLinkButKeepsTheHyperlinkStyle()
    {
        var (wb, sheet, ctx) = Make();
        AddLink(sheet, ctx, 1, "https://example.com/a", "Link A");
        new ClearContentsCommand(sheet.Id, new GridRange(A(sheet, 1), A(sheet, 1))).Apply(ctx).Success.Should().BeTrue();
        sheet.Hyperlinks.Should().NotContainKey(A(sheet, 1));
        sheet.GetValue(1, 1).Should().Be(BlankValue.Instance);
        IsLinkStyled(wb, sheet, 1).Should().BeTrue("Excel keeps the Hyperlink cell style on the cleared cell");
    }

    [Fact]
    public void TypingTextOrAFormulaOverALinkKeepsTheLink()
    {
        var (_, sheet, ctx) = Make();
        AddLink(sheet, ctx, 1, "https://example.com/a", "Link A");
        AddLink(sheet, ctx, 2, "https://example.com/b", "Link B");
        new EditCellsCommand(sheet.Id, A(sheet, 1), new TextValue("typed over")).Apply(ctx).Success.Should().BeTrue();
        EditCellsCommand.ForFormula(sheet.Id, A(sheet, 2), "1+1").Apply(ctx).Success.Should().BeTrue();
        sheet.Hyperlinks[A(sheet, 1)].Should().Be("https://example.com/a");
        sheet.Hyperlinks[A(sheet, 2)].Should().Be("https://example.com/b");
    }

    [Fact]
    public void EnteringAnEmptyValueDropsTheLink()
    {
        var (_, sheet, ctx) = Make();
        AddLink(sheet, ctx, 1, "https://example.com/a", "Link A");
        new EditCellsCommand(sheet.Id, A(sheet, 1), BlankValue.Instance).Apply(ctx).Success.Should().BeTrue();
        sheet.Hyperlinks.Should().NotContainKey(A(sheet, 1));
    }

    [Fact]
    public void SetHyperlinkStylesTheCellAndKeepsNothingElse()
    {
        var (wb, sheet, ctx) = Make();
        AddLink(sheet, ctx, 1, "https://example.com/a", "Example A");
        sheet.GetValue(1, 1).Should().Be(new TextValue("Example A"));
        IsLinkStyled(wb, sheet, 1).Should().BeTrue();
    }

    [Fact]
    public void DragFillCopiesTextStyleAndTheLink()
    {
        var (wb, sheet, ctx) = Make();
        AddLink(sheet, ctx, 10, "https://example.com/x", "X");
        var source = new GridRange(A(sheet, 10), A(sheet, 10));
        var fill = new GridRange(A(sheet, 11), A(sheet, 12));
        new AutofillCommand(sheet.Id, source, fill).Apply(ctx).Success.Should().BeTrue();
        sheet.GetValue(11, 1).Should().Be(new TextValue("X"));
        // Excel (Hyperlinks.Count grows by one per fill) copies the link onto the filled cells.
        sheet.Hyperlinks.Should().ContainKey(A(sheet, 10));
        sheet.Hyperlinks.Should().ContainKey(A(sheet, 11));
        sheet.Hyperlinks.Should().ContainKey(A(sheet, 12));
        IsLinkStyled(wb, sheet, 11).Should().BeTrue();
    }

    [Fact]
    public void SortMovesLinksWithTheirRows()
    {
        var (_, sheet, ctx) = Make();
        AddLink(sheet, ctx, 1, "https://b.example", "b");
        AddLink(sheet, ctx, 2, "https://a.example", "a");
        new SortCommand(sheet.Id, new GridRange(A(sheet, 1), A(sheet, 2)), 0, true).Apply(ctx).Success.Should().BeTrue();
        sheet.GetValue(1, 1).Should().Be(new TextValue("a"));
        sheet.Hyperlinks[A(sheet, 1)].Should().Be("https://a.example");
        sheet.Hyperlinks[A(sheet, 2)].Should().Be("https://b.example");
    }
}
