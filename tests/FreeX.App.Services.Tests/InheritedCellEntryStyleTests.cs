using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

public sealed class InheritedCellEntryStyleTests
{
    [Fact]
    public void TextEntry_UsesInheritedFormatForPopulatedCells()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var textStyle = workbook.RegisterStyle(new CellStyle { NumberFormat = "@" });
        var generalStyle = workbook.RegisterStyle(new CellStyle { NumberFormat = "General", Bold = true });
        sheet.RowStyles[2] = textStyle;
        sheet.ColumnStyles[3] = textStyle;
        var rowCell = new CellAddress(sheet.Id, 2, 1);
        var columnCell = new CellAddress(sheet.Id, 1, 3);
        var explicitCell = new CellAddress(sheet.Id, 2, 3);
        sheet.SetCell(rowCell, new TextValue("old"));
        sheet.SetCell(columnCell, new TextValue("old"));
        var cell = Cell.FromValue(new TextValue("old"));
        cell.StyleId = generalStyle;
        sheet.SetCell(explicitCell, cell);

        foreach (var address in new[] { rowCell, columnCell })
        {
            WorkbookSession.GetCellStyleId(sheet, address).Should().Be(textStyle);
            CellEntryParser.CreateCell("007", address, false, workbook).Value
                .Should().BeOfType<TextValue>().Which.Value.Should().Be("007");
        }
        WorkbookSession.GetCellStyleId(sheet, explicitCell).Should().Be(generalStyle);
        CellEntryParser.CreateCell("007", explicitCell, false, workbook).Value
            .Should().BeOfType<NumberValue>().Which.Value.Should().Be(7);
    }

    [Fact]
    public void MultilineEntry_PreservesInheritedFormattingWhenEnablingWrap()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var inherited = workbook.RegisterStyle(new CellStyle { Bold = true, Locked = false });
        sheet.RowStyles[2] = inherited;
        var address = new CellAddress(sheet.Id, 2, 1);
        sheet.SetCell(address, new TextValue("old"));

        var result = CellEntryParser.CreateCell("first\nsecond", address, false, workbook);
        var style = workbook.GetStyle(result.StyleId);
        style.WrapText.Should().BeTrue();
        style.Bold.Should().BeTrue();
        style.Locked.Should().BeFalse();
    }
}
