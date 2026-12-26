using FluentAssertions;
using FreeX.Core.IO;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

public sealed class XlsxHeaderFooterIndependentPagesTests
{
    [Fact]
    public void SaveAndLoad_DifferentFirstAndEvenPagesDoNotInheritOddSections()
    {
        var workbook = new Workbook("Header sections");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.DifferentFirstPageHeaderFooter = true;
        sheet.DifferentOddEvenHeaderFooter = true;
        sheet.PageHeader = new WorksheetHeaderFooter("Odd &&Left", "Odd center", "Odd right");
        sheet.FirstPageHeader = new WorksheetHeaderFooter("", "First center", "");
        sheet.EvenPageHeader = new WorksheetHeaderFooter("", "", "Even right");
        sheet.PageFooter = new WorksheetHeaderFooter("Odd footer", "", "");
        sheet.FirstPageFooter = new WorksheetHeaderFooter("", "", "");
        sheet.EvenPageFooter = new WorksheetHeaderFooter("", "Even footer", "");
        var adapter = new XlsxFileAdapter();
        using var stream = new MemoryStream();
        adapter.Save(workbook, stream);
        stream.Position = 0;
        var loaded = adapter.Load(stream);
        using var resaved = new MemoryStream();
        adapter.Save(loaded, resaved);
        resaved.Position = 0;
        var result = adapter.Load(resaved).Sheets.Single();
        result.PageHeader.Should().Be(sheet.PageHeader);
        result.FirstPageHeader.Should().Be(sheet.FirstPageHeader);
        result.EvenPageHeader.Should().Be(sheet.EvenPageHeader);
        result.PageFooter.Should().Be(sheet.PageFooter);
        result.FirstPageFooter.Should().Be(sheet.FirstPageFooter);
        result.EvenPageFooter.Should().Be(sheet.EvenPageFooter);
    }
}
