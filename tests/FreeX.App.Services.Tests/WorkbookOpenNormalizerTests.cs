using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

public sealed class WorkbookOpenNormalizerTests
{
    [Theory]
    [InlineData(".csv")]
    [InlineData(".txt")]
    [InlineData(".tsv")]
    [InlineData(".tab")]
    public void ApplyTextWorkbookSheetName_RenamesSingleSheetTextWorkbook(string extension)
    {
        var workbook = new Workbook("Loaded");
        workbook.AddSheet("Sheet1");

        WorkbookOpenNormalizer.ApplyTextWorkbookSheetName(
            workbook,
            extension,
            "Very Long Sales [Draft] Import Name 2026");

        workbook.Sheets.Single().Name.Should().Be("Very Long Sales _Draft_ Import");
    }

    [Fact]
    public void ApplyTextWorkbookSheetName_LeavesNonTextWorkbookAlone()
    {
        var workbook = new Workbook("Loaded");
        workbook.AddSheet("Sheet1");

        WorkbookOpenNormalizer.ApplyTextWorkbookSheetName(workbook, ".xlsx", "Loaded workbook");

        workbook.Sheets.Single().Name.Should().Be("Sheet1");
    }

    [Fact]
    public void ApplyAutoRowHeightsForLargerFonts_GrowsRowsWithoutStoredHeight()
    {
        var workbook = new Workbook("Loaded");
        var sheet = workbook.AddSheet("Sheet1");
        var title = workbook.RegisterStyle(new CellStyle { FontSize = 16, Bold = true });
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new Cell { Value = new TextValue("Quarterly sales"), StyleId = title });
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("Region"));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new Cell { Value = new TextValue("Kept"), StyleId = title });
        sheet.RowHeights[3] = 18;

        WorkbookOpenNormalizer.ApplyAutoRowHeightsForLargerFonts(workbook);

        sheet.RowHeights.Should().ContainKey(1u);
        sheet.RowHeights[1].Should().BeGreaterThan(sheet.DefaultRowHeight);
        sheet.RowHeights.Should().NotContainKey(2u, "a default-font row keeps the default height");
        sheet.RowHeights[3].Should().Be(18, "a stored row height wins, as in Excel");
    }

    [Fact]
    public void ApplyAutoRowHeightsForLargerFonts_LeavesDefaultFontRowsAtAShorterFileDefault()
    {
        // Excel's own files store defaultRowHeight="14.5" for Calibri 11; those rows stay auto-sized.
        var workbook = new Workbook("Loaded");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.DefaultRowHeight = 14.5 * 96.0 / 72.0;
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Item"));

        WorkbookOpenNormalizer.ApplyAutoRowHeightsForLargerFonts(workbook);

        sheet.RowHeights.Should().BeEmpty();
    }
}
