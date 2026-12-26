using ClosedXML.Excel;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

public sealed class XlsxCenterAcrossSelectionTests
{
    [Fact]
    public void CenterAcrossSelectionRemainsDistinctOnImportAndFullSave()
    {
        using var source = new MemoryStream();
        using (var excel = new XLWorkbook())
        {
            var sheet = excel.AddWorksheet("Sheet1");
            sheet.Cell("A1").Value = "Across";
            sheet.Range("A1:C1").Style.Alignment.Horizontal = XLAlignmentHorizontalValues.CenterContinuous;
            sheet.Cell("A2").Value = "Single";
            sheet.Cell("A2").Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
            excel.SaveAs(source);
        }

        source.Position = 0;
        var adapter = new XlsxFileAdapter();
        var loaded = adapter.Load(source);
        var loadedSheet = loaded.Sheets[0];
        var across = loaded.GetStyle(loadedSheet.GetCell(new CellAddress(loadedSheet.Id, 1, 1))!.StyleId);
        var single = loaded.GetStyle(loadedSheet.GetCell(new CellAddress(loadedSheet.Id, 2, 1))!.StyleId);
        across.HorizontalAlignment.Should().Be(HorizontalAlignment.CenterAcrossSelection);
        single.HorizontalAlignment.Should().Be(HorizontalAlignment.Center);

        // A new workbook exercises the full writer rather than source-package preservation.
        var rebuilt = new Workbook("Rebuilt");
        var target = rebuilt.AddSheet("Sheet1");
        foreach (var column in new uint[] { 1, 2, 3 })
        {
            var address = new CellAddress(target.Id, 1, column);
            target.SetCell(address, new TextValue(column == 1 ? "Across" : ""));
            target.GetCell(address)!.StyleId = rebuilt.RegisterStyle(across);
        }
        var singleAddress = new CellAddress(target.Id, 2, 1);
        target.SetCell(singleAddress, new TextValue("Single"));
        target.GetCell(singleAddress)!.StyleId = rebuilt.RegisterStyle(single);

        using var output = new MemoryStream();
        adapter.Save(rebuilt, output);
        output.Position = 0;
        using var result = new XLWorkbook(output);
        result.Worksheet("Sheet1").Cell("A1").Style.Alignment.Horizontal
            .Should().Be(XLAlignmentHorizontalValues.CenterContinuous);
        result.Worksheet("Sheet1").Cell("A2").Style.Alignment.Horizontal
            .Should().Be(XLAlignmentHorizontalValues.Center);
    }
}
