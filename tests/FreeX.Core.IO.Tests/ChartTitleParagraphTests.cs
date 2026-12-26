using System.Xml.Linq;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

public sealed class ChartTitleParagraphTests
{
    [Fact]
    public void ReadTitleCombinesRunsBreaksAndEmptyParagraphs()
    {
        var xml = XDocument.Parse("""
            <c:chartSpace xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart"
                          xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main">
              <c:chart><c:title><c:tx><c:rich><a:bodyPr/>
                <a:p><a:r><a:t>First</a:t></a:r><a:r><a:t> part</a:t></a:r><a:br/>
                  <a:fld><a:t>Field</a:t></a:fld></a:p>
                <a:p/><a:p><a:r><a:t>Last</a:t></a:r></a:p>
              </c:rich></c:tx></c:title></c:chart>
            </c:chartSpace>
            """);
        Assert.Equal("First part\nField\n\nLast", XlsxChartLevelReader.ReadTitle(xml));
        Assert.Equal("First part\nField\n\nLast", XlsxChartTitleText.Read(xml.Root));
    }

    [Fact]
    public void ChartAndAxisTitlesKeepLineBreaksAfterXlsxRoundTrip()
    {
        var workbook = new Workbook("Title lines");
        var sheet = workbook.AddSheet("Data");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(10));
        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.Column, DataRange = GridRange.Parse("A1:A1", sheet.Id),
            FirstRowIsHeader = false, FirstColIsCategories = false,
            Title = "Chart\r\n\r\nTitle", XAxisTitle = "Category\nAxis", YAxisTitle = "Value\nAxis"
        });
        var adapter = new XlsxFileAdapter();
        using var stream = new MemoryStream();
        adapter.Save(workbook, stream);
        stream.Position = 0;
        var chart = Assert.Single(adapter.Load(stream).GetSheetAt(0).Charts);
        Assert.Equal("Chart\n\nTitle", chart.Title);
        Assert.Equal("Category\nAxis", chart.XAxisTitle);
        Assert.Equal("Value\nAxis", chart.YAxisTitle);
    }
}
