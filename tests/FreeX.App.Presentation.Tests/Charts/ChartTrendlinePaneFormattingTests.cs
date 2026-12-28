using FluentAssertions;
using FreeX.App.Presentation.Charts.Selection;
using FreeX.Core.IO;
using FreeX.Core.Model;
using static FreeX.App.Presentation.Tests.Charts.ChartLayoutTestData;

namespace FreeX.App.Presentation.Tests.Charts;

public sealed class ChartTrendlinePaneFormattingTests
{
    private const string Extra = """
        <trendline xmlns="http://schemas.openxmlformats.org/drawingml/2006/chart">
          <name>Second</name><spPr><a:ln xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main" w="25400">
            <a:solidFill><a:srgbClr val="123456"/></a:solidFill><a:prstDash val="dash"/>
          </a:ln></spPr><trendlineType val="linear"/><forward val="2"/>
          <extLst><ext uri="test"><custom xmlns="urn:test">keep</custom></ext></extLst>
        </trendline>
        """;

    private static ChartModel ChartWithTrends() => Chart(ChartType.Line, chart =>
    {
        chart.ShowLinearTrendline = true;
        chart.SeriesTrendlines =
        [
            new ChartSeriesTrendline { SeriesIndex = 0, Name = "Primary", Type = ChartTrendlineType.Polynomial, Order = 3 },
            new ChartSeriesTrendline { SeriesIndex = 1, Name = "Other", Thickness = 4 }
        ];
        chart.AdditionalSeriesTrendlinesXml = [new ChartSeriesRawXmlEntry(0, Extra)];
    });

    [Fact]
    public void PaneShowsSelectedTrendlineSettings()
    {
        var chart = ChartWithTrends();
        var primary = ChartFormatPanePlanner.Build(chart, ChartElementRef.ForTrendline(0));
        primary.Rows.Select(row => row.Id).Should().Contain(
        [
            ChartFormatPanePlanner.RowTrendlineType, ChartFormatPanePlanner.RowTrendlineOrder,
            ChartFormatPanePlanner.RowTrendlineColor, ChartFormatPanePlanner.RowTrendlineWidth,
            ChartFormatPanePlanner.RowTrendlineDash
        ]);
        primary.Rows.Single(row => row.Id == ChartFormatPanePlanner.RowTrendlineType).Value.Should().Be("Polynomial");
        primary.Rows.Single(row => row.Id == ChartFormatPanePlanner.RowTrendlineOrder).Value.Should().Be("3");
        chart.SeriesTrendlines[0] = chart.SeriesTrendlines[0] with { Type = ChartTrendlineType.MovingAverage, Period = 5 };
        ChartFormatPanePlanner.Build(chart, ChartElementRef.ForTrendline(0)).Rows
            .Single(row => row.Id == ChartFormatPanePlanner.RowTrendlinePeriod).Value.Should().Be("5");

        var additional = ChartFormatPanePlanner.Build(chart, ChartElementRef.ForTrendline(0, 1));
        additional.Rows.Single(row => row.Id == ChartFormatPanePlanner.RowTrendlineType).Value.Should().Be("Linear");
        additional.Rows.Single(row => row.Id == ChartFormatPanePlanner.RowTrendlineColor).Value.Should().Be("#123456");
    }

    [Theory]
    [InlineData(ChartFormatPanePlanner.RowTrendlineType, "MovingAverage")]
    [InlineData(ChartFormatPanePlanner.RowTrendlinePeriod, "5")]
    [InlineData(ChartFormatPanePlanner.RowTrendlineOrder, "4")]
    [InlineData(ChartFormatPanePlanner.RowTrendlineColor, "#AABBCC")]
    [InlineData(ChartFormatPanePlanner.RowTrendlineWidth, "3")]
    [InlineData(ChartFormatPanePlanner.RowTrendlineDash, "Dot")]
    public void PrimaryEditsTargetOnlySelectedSeries(string rowName, string value)
    {
        var chart = ChartWithTrends();
        var row = rowName;
        var options = ChartFormatPanePlanner.Plan(chart, ChartElementRef.ForTrendline(0), row, value);
        options.Should().NotBeNull();
        options!.TrendlineTargetSeriesIndex.Should().Be(0);
        switch (rowName)
        {
            case ChartFormatPanePlanner.RowTrendlineType: options.TrendlineType.Should().Be(ChartTrendlineType.MovingAverage); break;
            case ChartFormatPanePlanner.RowTrendlinePeriod: options.TrendlinePeriod.Should().Be(5); break;
            case ChartFormatPanePlanner.RowTrendlineOrder: options.TrendlineOrder.Should().Be(4); break;
            case ChartFormatPanePlanner.RowTrendlineColor: options.TrendlineColor.Should().Be(new CellColor(0xAA, 0xBB, 0xCC)); break;
            case ChartFormatPanePlanner.RowTrendlineWidth: options.TrendlineThickness.Should().Be(3); break;
            case ChartFormatPanePlanner.RowTrendlineDash: options.TrendlineDashStyle.Should().Be(ChartLineDashStyle.Dot); break;
        }
        options.SeriesTrendlines.Should().BeNull();
        options.AdditionalSeriesTrendlinesXml.Should().BeNull();
        chart.SeriesTrendlines[1].Name.Should().Be("Other");
        chart.AdditionalSeriesTrendlinesXml.Single().RawXml.Should().Be(Extra);
    }

    [Fact]
    public void AdditionalEditsPreservePrimaryOtherSeriesAndUnknownXml()
    {
        var chart = ChartWithTrends();
        var selected = ChartElementRef.ForTrendline(0, 1);
        var options = ChartFormatPanePlanner.Plan(chart, selected, ChartFormatPanePlanner.RowTrendlineColor, "#AABBCC")!;
        options.SeriesTrendlines.Should().BeNull();
        options.TrendlineTargetSeriesIndex.Should().BeNull();
        var xml = options.AdditionalSeriesTrendlinesXml!.Single().RawXml;
        var updated = ChartTrendlineXmlReader.Read(xml, 0)!;
        updated.Color.Should().Be(new CellColor(0xAA, 0xBB, 0xCC));
        updated.Name.Should().Be("Second");
        updated.Forward.Should().Be(2);
        xml.Should().Contain("urn:test");
        chart.AdditionalSeriesTrendlinesXml.Single().RawXml.Should().Be(Extra);
        chart.SeriesTrendlines[0].Name.Should().Be("Primary");
        chart.SeriesTrendlines[1].Name.Should().Be("Other");
    }

    [Fact]
    public void ClearingColorResetsOnlyTheSelectedTrendline()
    {
        var chart = ChartWithTrends();
        chart.SeriesTrendlines[0] = chart.SeriesTrendlines[0] with
        {
            Color = new CellColor(1, 2, 3),
            ThemeColor = new WorkbookThemeColorReference(WorkbookThemeColorSlot.Accent1)
        };
        var primary = ChartFormatPanePlanner.Plan(chart, ChartElementRef.ForTrendline(0),
            ChartFormatPanePlanner.RowTrendlineColor, "")!;
        primary.TrendlineTargetSeriesIndex.Should().Be(0);
        primary.ClearTrendlineColor.Should().BeTrue();
        primary.TrendlineColor.Should().BeNull();

        var additional = ChartFormatPanePlanner.Plan(chart, ChartElementRef.ForTrendline(0, 1),
            ChartFormatPanePlanner.RowTrendlineColor, "")!;
        var xml = additional.AdditionalSeriesTrendlinesXml!.Single().RawXml;
        ChartTrendlineXmlReader.Read(xml, 0)!.Color.Should().BeNull();
        ChartTrendlineXmlReader.Read(xml, 0)!.ThemeColor.Should().BeNull();
        xml.Should().Contain("urn:test");
        chart.SeriesTrendlines[0].Color.Should().Be(new CellColor(1, 2, 3));
        chart.AdditionalSeriesTrendlinesXml.Single().RawXml.Should().Be(Extra);
    }

    [Theory]
    [InlineData(ChartFormatPanePlanner.RowTrendlineType, "999")]
    [InlineData(ChartFormatPanePlanner.RowTrendlinePeriod, "1")]
    [InlineData(ChartFormatPanePlanner.RowTrendlinePeriod, "2.5")]
    [InlineData(ChartFormatPanePlanner.RowTrendlineOrder, "7")]
    [InlineData(ChartFormatPanePlanner.RowTrendlineColor, "invalid")]
    [InlineData(ChartFormatPanePlanner.RowTrendlineWidth, "NaN")]
    [InlineData(ChartFormatPanePlanner.RowTrendlineWidth, "0")]
    [InlineData(ChartFormatPanePlanner.RowTrendlineDash, "999")]
    public void InvalidEditsAreRejectedForBothTrendlines(string rowName, string value)
    {
        var chart = ChartWithTrends();
        var row = rowName;
        ChartFormatPanePlanner.Plan(chart, ChartElementRef.ForTrendline(0), row, value).Should().BeNull();
        ChartFormatPanePlanner.Plan(chart, ChartElementRef.ForTrendline(0, 1), row, value).Should().BeNull();
    }
}
