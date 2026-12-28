using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

public sealed class ChartLegendTypefaceRoundTripTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Legend_typefaces_survive_round_trip(bool xlsx)
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.Column,
            DataRange = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 5, 3)),
            LegendFontFamily = "+mn-lt",
            LegendEntries = [new ChartLegendEntryModel(1, null, TextFontFamily: "Courier New")]
        });
        IFileAdapter adapter = xlsx ? new XlsxFileAdapter() : new NativeJsonAdapter();
        using var stream = new MemoryStream();
        adapter.Save(workbook, stream);
        stream.Position = 0;
        var chart = adapter.Load(stream).GetSheetAt(0).Charts.Single();
        chart.LegendFontFamily.Should().Be("+mn-lt");
        chart.LegendEntries.Single().TextFontFamily.Should().Be("Courier New");
    }
}
