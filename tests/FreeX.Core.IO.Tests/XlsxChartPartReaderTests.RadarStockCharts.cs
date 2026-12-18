using FluentAssertions;
using FreeX.Core.IO;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

public sealed partial class XlsxChartPartReaderTests
{
    [Fact]
    public void LiveStockNameReferencesSurviveSaveAndReopen()
    {
        var workbook = new Workbook("Live stock");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.Stock,
            StockSubtype = StockChartSubtype.VolumeHighLowClose,
            DataRange = GridRange.Parse("A1:E4", sheet.Id),
            StockPriceSeriesIndexes = [4, 8, 12],
            StockVolumeNameFormula = "Sheet1!$G$1",
            SeriesNameOverrides = [new(4, "Sheet1!$H$1"), new(8, "Sheet1!$I$1"), new(12, "Sheet1!$J$1")]
        });
        using var stream = new MemoryStream();
        var adapter = new XlsxFileAdapter();
        adapter.Save(workbook, stream);
        stream.Position = 0;
        var chart = adapter.Load(stream).GetSheetAt(0).Charts.Single();
        chart.StockPriceSeriesIndexes.Should().Equal(1, 2, 3);
        chart.StockVolumeNameFormula.Should().Be("Sheet1!$G$1");
        chart.SeriesNameOverrides.Select(entry => entry.Formula).Should().Equal("Sheet1!$H$1", "Sheet1!$I$1", "Sheet1!$J$1");
    }

    [Fact]
    public void TryReadSupportedChart_CachedVolumeStockPreservesDimensionNames()
    {
        static string Series(int index, string name, int value) => $$"""
            <c:ser><c:idx val="{{index}}"/><c:order val="{{index}}"/>
              <c:tx><c:strRef><c:f>'Sheet1'!{{(index == 0 ? "$B$1" : "$F$1")}}</c:f><c:strCache><c:pt idx="0"><c:v>{{name}}</c:v></c:pt></c:strCache></c:strRef></c:tx>
              <c:cat><c:strRef><c:f>'Sheet1'!rngCategories</c:f><c:strCache><c:pt idx="0"><c:v>D1</c:v></c:pt></c:strCache></c:strRef></c:cat>
              <c:val><c:numRef><c:f>'Sheet1'!rngValues{{index}}</c:f><c:numCache><c:ptCount val="1"/><c:pt idx="0"><c:v>{{value}}</c:v></c:pt></c:numCache></c:numRef></c:val>
            </c:ser>
            """;
        var xml = ParseChartXml($$"""
            <c:chartSpace xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart">
              <c:chart><c:plotArea>
                <c:barChart><c:barDir val="col"/>{{Series(0, "Trades", 100)}}</c:barChart>
                <c:stockChart>{{Series(4, "Peak", 15)}}{{Series(8, "Floor", 8)}}{{Series(12, "Close", 12)}}</c:stockChart>
              </c:plotArea></c:chart>
            </c:chartSpace>
            """);

        var workbook = new Workbook("Cached stock");
        var sheet = workbook.AddSheet("Sheet1");
        XlsxChartPartReader.TryReadSupportedChart(xml, sheet.Id, out var chart).Should().BeTrue();
        chart.EmbeddedSeriesData.Should().NotBeNull();
        chart.EmbeddedSeriesData![0].StockVolumeName.Should().Be("Trades");
        chart.EmbeddedSeriesData[0].StockVolumeValues.Should().Equal(100);
        chart.EmbeddedSeriesData.Select(series => series.SeriesName).Should().Equal("Peak", "Floor", "Close");
        chart.StockPriceSeriesIndexes.Should().Equal(4, 8, 12);
        chart.StockVolumeNameFormula.Should().Be("'Sheet1'!$B$1");
        chart.SeriesNameOverrides.Select(entry => entry.SeriesIndex).Should().Equal(4, 8, 12);

        sheet.Charts.Add(chart);
        using var stream = new MemoryStream();
        var adapter = new XlsxFileAdapter();
        adapter.Save(workbook, stream);
        stream.Position = 0;
        var reloaded = adapter.Load(stream).GetSheetAt(0).Charts.Should().ContainSingle().Subject;
        reloaded.EmbeddedSeriesData.Should().NotBeNull();
        reloaded.EmbeddedSeriesData![0].StockVolumeName.Should().Be("Trades");
        reloaded.EmbeddedSeriesData[0].StockVolumeValues.Should().Equal(100);
        reloaded.EmbeddedSeriesData.Select(series => series.SeriesName).Should().Equal("Peak", "Floor", "Close");
        reloaded.StockPriceSeriesIndexes.Should().Equal(4, 8, 12);
        reloaded.StockVolumeNameFormula.Should().Be("'Sheet1'!$B$1");
        reloaded.SeriesNameOverrides.Select(entry => entry.SeriesIndex).Should().Equal(4, 8, 12);
        reloaded.SeriesNameOverrides.Select(entry => entry.Formula).Should().Equal("'Sheet1'!$F$1", "'Sheet1'!$F$1", "'Sheet1'!$F$1");
    }

    [Theory]
    [InlineData("radarChart", ChartType.Radar)]
    [InlineData("stockChart", ChartType.Stock)]
    public void TryReadSupportedChart_ReadsRadarAndStockChartFamilies(string chartElementName, ChartType expectedType)
    {
        var sheetId = SheetId.New();
        var chartXml = ParseChartXml($$"""
            <c:chartSpace xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart"
                          xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main"
                          xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
              <c:chart>
                <c:title><c:tx><c:rich><a:p><a:r><a:t>Market View</a:t></a:r></a:p></c:rich></c:tx></c:title>
                <c:plotArea>
                  <c:{{chartElementName}}>
                    <c:ser>
                      <c:idx val="0"/>
                      <c:order val="0"/>
                      <c:tx><c:strRef><c:f>Sheet1!$B$1</c:f></c:strRef></c:tx>
                      <c:cat><c:strRef><c:f>Sheet1!$A$2:$A$4</c:f></c:strRef></c:cat>
                      <c:val><c:numRef><c:f>Sheet1!$B$2:$B$4</c:f></c:numRef></c:val>
                    </c:ser>
                  </c:{{chartElementName}}>
                  <c:catAx><c:axId val="1"/><c:crossAx val="2"/></c:catAx>
                  <c:valAx><c:axId val="2"/><c:crossAx val="1"/></c:valAx>
                </c:plotArea>
              </c:chart>
            </c:chartSpace>
            """);

        XlsxChartPartReader.TryReadSupportedChart(chartXml, sheetId, out var chart)
            .Should().BeTrue();

        chart.Type.Should().Be(expectedType);
        chart.Title.Should().Be("Market View");
        chart.DataRange.Start.Row.Should().Be(1);
        chart.DataRange.Start.Col.Should().Be(1);
        chart.DataRange.End.Row.Should().Be(4);
        chart.DataRange.End.Col.Should().Be(2);
        chart.FirstRowIsHeader.Should().BeTrue();
        chart.FirstColIsCategories.Should().BeTrue();
    }

    [Fact]
    public void TryReadSupportedChart_ReadsVolumeOpenHighLowCloseStockChart()
    {
        var sheetId = SheetId.New();
        var chartXml = ParseChartXml("""
            <c:chartSpace xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart"
                          xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main">
              <c:chart>
                <c:title><c:tx><c:rich><a:p><a:r><a:t>OHLCV</a:t></a:r></a:p></c:rich></c:tx></c:title>
                <c:plotArea>
                  <c:barChart>
                    <c:barDir val="col"/>
                    <c:grouping val="clustered"/>
                    <c:ser>
                      <c:idx val="0"/>
                      <c:order val="0"/>
                      <c:tx><c:strRef><c:f>Sheet1!$B$1</c:f></c:strRef></c:tx>
                      <c:cat><c:strRef><c:f>Sheet1!$A$2:$A$4</c:f></c:strRef></c:cat>
                      <c:val><c:numRef><c:f>Sheet1!$B$2:$B$4</c:f></c:numRef></c:val>
                    </c:ser>
                  </c:barChart>
                  <c:stockChart>
                    <c:ser>
                      <c:idx val="1"/>
                      <c:order val="1"/>
                      <c:tx><c:strRef><c:f>Sheet1!$C$1</c:f></c:strRef></c:tx>
                      <c:cat><c:strRef><c:f>Sheet1!$A$2:$A$4</c:f></c:strRef></c:cat>
                      <c:val><c:numRef><c:f>Sheet1!$C$2:$C$4</c:f></c:numRef></c:val>
                    </c:ser>
                    <c:ser>
                      <c:idx val="2"/>
                      <c:order val="2"/>
                      <c:tx><c:strRef><c:f>Sheet1!$D$1</c:f></c:strRef></c:tx>
                      <c:cat><c:strRef><c:f>Sheet1!$A$2:$A$4</c:f></c:strRef></c:cat>
                      <c:val><c:numRef><c:f>Sheet1!$D$2:$D$4</c:f></c:numRef></c:val>
                    </c:ser>
                    <c:ser>
                      <c:idx val="3"/>
                      <c:order val="3"/>
                      <c:tx><c:strRef><c:f>Sheet1!$E$1</c:f></c:strRef></c:tx>
                      <c:cat><c:strRef><c:f>Sheet1!$A$2:$A$4</c:f></c:strRef></c:cat>
                      <c:val><c:numRef><c:f>Sheet1!$E$2:$E$4</c:f></c:numRef></c:val>
                    </c:ser>
                    <c:ser>
                      <c:idx val="4"/>
                      <c:order val="4"/>
                      <c:tx><c:strRef><c:f>Sheet1!$F$1</c:f></c:strRef></c:tx>
                      <c:cat><c:strRef><c:f>Sheet1!$A$2:$A$4</c:f></c:strRef></c:cat>
                      <c:val><c:numRef><c:f>Sheet1!$F$2:$F$4</c:f></c:numRef></c:val>
                    </c:ser>
                    <c:hiLowLines/>
                    <c:upDownBars/>
                  </c:stockChart>
                </c:plotArea>
              </c:chart>
            </c:chartSpace>
            """);

        XlsxChartPartReader.TryReadSupportedChart(chartXml, sheetId, out var chart)
            .Should().BeTrue();

        chart.Type.Should().Be(ChartType.Stock);
        chart.StockSubtype.Should().Be(StockChartSubtype.VolumeOpenHighLowClose);
        chart.ShowHighLowLines.Should().BeTrue();
        chart.ShowUpDownBars.Should().BeTrue();
        chart.DataRange.Should().Be(new GridRange(
            new CellAddress(sheetId, 1, 1),
            new CellAddress(sheetId, 4, 6)));
    }
}
