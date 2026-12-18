using FluentAssertions;
using FreeX.Core.Commands;

namespace FreeX.Core.Model.Tests;

public sealed class AddSheetPaperSizeTests
{
    [Fact]
    public void InsertedSheet_TakesTheWorkbooksPaperSize_LikeExcel()
    {
        var wb = new Workbook("test");
        var sheet1 = wb.AddSheet("Sheet1");
        sheet1.PaperSize = WorksheetPaperSize.Letter;
        sheet1.PaperSizeCode = PaperSizeCodes.GetCode(WorksheetPaperSize.Letter);

        new AddSheetCommand("Sheet2", insertIndex: 0).Apply(new TestCommandContext(wb));

        var added = wb.Sheets[0];
        added.Name.Should().Be("Sheet2");
        added.PaperSize.Should().Be(WorksheetPaperSize.Letter);
        added.PaperSizeCode.Should().Be(sheet1.PaperSizeCode);
    }
}
