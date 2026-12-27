using System.Xml.Linq;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

public sealed class RichChartTitleTests
{
    private const string TitleXml = """
        <c:title xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart"
                 xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main">
          <c:tx><c:rich><a:bodyPr/><a:p>
            <a:r><a:rPr b="1" sz="1200"><a:solidFill><a:srgbClr val="D21428"/></a:solidFill></a:rPr><a:t>Net </a:t></a:r>
            <a:r><a:rPr i="1" b="0" sz="1600"/><a:t>revenue</a:t></a:r>
          </a:p></c:rich></c:tx>
        </c:title>
        """;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RichTitleSurvivesRoundTrip(bool native)
    {
        var workbook = new Workbook("Rich title");
        var sheet = workbook.AddSheet("Data");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(10));
        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.Column, DataRange = GridRange.Parse("A1:A1", sheet.Id),
            FirstRowIsHeader = false, FirstColIsCategories = false,
            Title = "Net revenue", TitleVerbatimXml = TitleXml
        });
        IFileAdapter adapter = native ? new NativeJsonAdapter() : new XlsxFileAdapter();
        using var stream = new MemoryStream();
        adapter.Save(workbook, stream);
        stream.Position = 0;
        var loaded = Assert.Single(adapter.Load(stream).GetSheetAt(0).Charts);
        Assert.Equal("Net revenue", loaded.Title);
        XNamespace drawing = "http://schemas.openxmlformats.org/drawingml/2006/main";
        var runs = XElement.Parse(loaded.TitleVerbatimXml!).Descendants(drawing + "rPr").ToArray();
        Assert.Equal(2, runs.Length);
        Assert.Equal("1", (string?)runs[0].Attribute("b"));
        Assert.Equal("1", (string?)runs[1].Attribute("i"));
        Assert.Equal("1600", (string?)runs[1].Attribute("sz"));
    }
}
