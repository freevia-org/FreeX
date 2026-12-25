using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

public sealed class LinkedChartTitleTests
{
    [Fact]
    public void LinkedTitleReferenceAndCacheSurviveXlsxRoundTrip()
    {
        var workbook = new Workbook("Linked title");
        var sheet = workbook.AddSheet("Data");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(10));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Live title"));
        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.Column, DataRange = GridRange.Parse("A1:A1", sheet.Id),
            FirstRowIsHeader = false, FirstColIsCategories = false,
            Title = "Cached title", TitleFormula = "Data!$B$1"
        });
        var adapter = new XlsxFileAdapter();
        using var stream = new MemoryStream();
        adapter.Save(workbook, stream);
        stream.Position = 0;
        var chart = Assert.Single(adapter.Load(stream).GetSheetAt(0).Charts);
        Assert.Equal("Cached title", chart.Title);
        Assert.Equal("Data!$B$1", chart.TitleFormula);
    }
}
