using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

/// <summary>
/// Excel gives a cell whose formula is a HYPERLINK call the Hyperlink look (underlined, in the
/// theme's hyperlink colour). A cell that already has its own font colour keeps it.
/// </summary>
public sealed class HyperlinkFormulaStyleTests
{
    [Fact]
    public void HyperlinkFormula_GetsTheHyperlinkLook()
    {
        var (session, workbook, sheet) = CreateSession();

        session.CommitCellText("=HYPERLINK(\"#Sheet1!A1\",\"Top\")");

        var style = workbook.GetStyle(sheet.GetCell(1, 1)!.StyleId);
        style.Underline.Should().BeTrue();
        style.FontColor.Should().Be(workbook.Theme.ResolveColor(WorkbookThemeColorSlot.Hyperlink));
    }

    [Fact]
    public void OtherFormulas_AndCellsWithTheirOwnColour_AreLeftAlone()
    {
        var (session, workbook, sheet) = CreateSession();
        session.CommitCellText("=UPPER(\"x\")");
        workbook.GetStyle(sheet.GetCell(1, 1)!.StyleId).Underline.Should().BeFalse();

        var red = workbook.GetStyle(StyleId.Default).Clone();
        red.FontColor = new CellColor(255, 0, 0);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new Cell { StyleId = workbook.RegisterStyle(red) });
        session.CommitCellText("=HYPERLINK(\"#A1\",\"Top\")");

        var style = workbook.GetStyle(sheet.GetCell(1, 1)!.StyleId);
        style.Underline.Should().BeFalse();
        style.FontColor.Should().Be(new CellColor(255, 0, 0));
    }

    private static (WorkbookSession Session, Workbook Workbook, Sheet Sheet) CreateSession()
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        workbook.ActiveSheetIndex = 0;
        var session = new WorkbookSessionFactory().Create(
            new StartupWorkbookLoadResult(workbook, "Book.fxl", "Opened .fxl.", IsFallback: false),
            viewportHeight: 240,
            viewportWidth: 320);
        session.SelectRange(new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 1, 1)));
        return (session, workbook, sheet);
    }
}
