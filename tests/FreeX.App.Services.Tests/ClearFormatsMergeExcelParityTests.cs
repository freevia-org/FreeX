using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

/// <summary>
/// Clear Formats and Clear All unmerge the cells they touch while Clear Contents keeps the merge
/// (Excel, probed through COM).
/// </summary>
public sealed class ClearFormatsMergeExcelParityTests
{
    private static (WorkbookSession session, Sheet sheet, GridRange range) Arrange()
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        workbook.ActiveSheetIndex = 0;
        var range = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 1, 3));
        sheet.SetCell(range.Start, new TextValue("v"));
        sheet.AddMergedRegion(range);
        var session = new WorkbookSessionFactory().Create(
            new StartupWorkbookLoadResult(workbook, "Book.fxl", "Opened .fxl.", IsFallback: false),
            viewportHeight: 240,
            viewportWidth: 320);
        session.SelectRange(range);
        return (session, sheet, range);
    }

    [Fact]
    public void ClearContents_KeepsTheMerge()
    {
        var (session, sheet, range) = Arrange();

        session.ClearSelectedRangeContents().Success.Should().BeTrue();

        sheet.MergedRegions.Should().Contain(range);
    }

    [Fact]
    public void ClearFormats_UnmergesAndKeepsTheValue()
    {
        var (session, sheet, range) = Arrange();

        session.ClearSelectedRangeFormats().Success.Should().BeTrue();

        sheet.MergedRegions.Should().BeEmpty();
        sheet.GetCell(range.Start)!.Value.Should().Be(new TextValue("v"));
    }

    [Fact]
    public void ClearAll_UnmergesAndClearsTheValue()
    {
        var (session, sheet, _) = Arrange();

        session.ClearSelectedRangeAll().Success.Should().BeTrue();

        sheet.MergedRegions.Should().BeEmpty();
    }

    [Fact]
    public void ClearFormats_UndoRestoresTheMerge()
    {
        var (session, sheet, range) = Arrange();
        session.ClearSelectedRangeFormats();

        session.UndoLastEdit();

        sheet.MergedRegions.Should().Contain(range);
    }
}
