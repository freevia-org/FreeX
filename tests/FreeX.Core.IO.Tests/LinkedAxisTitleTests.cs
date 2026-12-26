using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

public sealed class LinkedAxisTitleTests
{
    [Fact]
    public void LinkedAxisTitlesRetainReferencesAndCachedTextAfterXlsxRoundTrip()
    {
        var workbook = new Workbook("Linked axes");
        var sheet = workbook.AddSheet("Data");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(10));
        static string Title(string cell, string cache) => $"""
            <c:title xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart">
              <c:tx><c:strRef><c:f>Data!{cell}</c:f><c:strCache><c:ptCount val="1"/>
                <c:pt idx="0"><c:v>{cache}</c:v></c:pt>
              </c:strCache></c:strRef></c:tx>
            </c:title>
            """;
        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.Column, DataRange = GridRange.Parse("A1:A1", sheet.Id),
            FirstRowIsHeader = false, FirstColIsCategories = false,
            XAxisTitle = "Category", YAxisTitle = "Value",
            XAxisTitleVerbatimXml = Title("$B$1", "Category"),
            YAxisTitleVerbatimXml = Title("$C$1", "Value")
        });
        var adapter = new XlsxFileAdapter();
        using var stream = new MemoryStream();
        adapter.Save(workbook, stream);
        stream.Position = 0;
        var loaded = adapter.Load(stream);
        var chart = Assert.Single(loaded.GetSheetAt(0).Charts);
        Assert.Equal("Category", chart.XAxisTitle);
        Assert.Equal("Value", chart.YAxisTitle);
        Assert.Contains("Data!$B$1", chart.XAxisTitleVerbatimXml);
        Assert.Contains("Data!$C$1", chart.YAxisTitleVerbatimXml);
        using var second = new MemoryStream();
        adapter.Save(loaded, second);
        second.Position = 0;
        Assert.Contains("Data!$C$1", Assert.Single(adapter.Load(second).GetSheetAt(0).Charts).YAxisTitleVerbatimXml);
    }
}
