using System.Xml.Linq;
using FluentAssertions;
using FreeX.App.Presentation.Charts;
using FreeX.App.Presentation.Charts.Editing;
using FreeX.App.Presentation.Charts.Selection;
using FreeX.Core.IO;
using FreeX.Core.Model;
using static FreeX.App.Presentation.Tests.Charts.ChartLayoutTestData;

namespace FreeX.App.Presentation.Tests.Charts;

public sealed class ChartAdditionalTrendlineEditingTests
{
    private const string Extra = """
        <trendline xmlns="http://schemas.openxmlformats.org/drawingml/2006/chart">
          <name>Second</name><trendlineType val="linear"/><forward val="2"/>
          <dispEq val="0"/><extLst><ext uri="test"><custom xmlns="urn:test">keep</custom></ext></extLst>
        </trendline>
        """;

    private static ChartModel ChartWithExtras() => Chart(ChartType.Line, chart =>
    {
        chart.ShowLinearTrendline = true;
        chart.SeriesTrendlines = [new ChartSeriesTrendline { SeriesIndex = 0, Name = "Primary" }];
        chart.AdditionalSeriesTrendlinesXml = [new ChartSeriesRawXmlEntry(0, Extra)];
    });

    [Fact]
    public void RemovingSelectedAdditionalLeavesPrimaryAndOtherAdditionalUntouched()
    {
        var chart = ChartWithExtras();
        var third = Extra.Replace("Second", "Third", StringComparison.Ordinal);
        chart.AdditionalSeriesTrendlinesXml.Add(new ChartSeriesRawXmlEntry(0, third));
        var selected = ChartTrendlinePlanner.ReadAdditional(chart, 0, 1)!.Value;
        var options = ChartTrendlinePlanner.PlanAdditional(chart, 0, 1, selected with { ShowTrendline = false })!;

        options.AdditionalSeriesTrendlinesXml!.Should().ContainSingle().Which.RawXml.Should().Be(third);
        options.SeriesTrendlines.Should().BeNull();
        chart.SeriesTrendlines.Single().Name.Should().Be("Primary");
        chart.AdditionalSeriesTrendlinesXml.Should().HaveCount(2);
    }

    [Fact]
    public void EditingAdditionalChangesOnlyItsFieldsAndPreservesUnknownXml()
    {
        var chart = ChartWithExtras();
        var input = ChartTrendlinePlanner.ReadAdditional(chart, 0, 1)!.Value;
        var options = ChartTrendlinePlanner.PlanAdditional(chart, 0, 1,
            input with { Type = ChartTrendlineType.Polynomial, Order = 3, ShowEquation = true })!;
        var xml = options.AdditionalSeriesTrendlinesXml!.Single().RawXml;
        var updated = ChartTrendlineXmlReader.Read(xml, 0)!;
        updated.Type.Should().Be(ChartTrendlineType.Polynomial);
        updated.Order.Should().Be(3);
        updated.ShowEquation.Should().BeTrue();
        updated.Forward.Should().Be(2);
        XDocument.Parse(xml).Descendants(XName.Get("custom", "urn:test")).Single().Value.Should().Be("keep");
        chart.AdditionalSeriesTrendlinesXml.Single().RawXml.Should().Be(Extra);
        chart.SeriesTrendlines.Single().Name.Should().Be("Primary");
    }

    [Fact]
    public void DeletePrimaryPromotesAdditionalAndKeepsItsOriginalXml()
    {
        var chart = ChartWithExtras();
        var plan = ChartElementCommandPlanner.PlanDelete(chart, ChartElementRef.ForTrendline(0));
        var promoted = plan.Options!.SeriesTrendlines!.Single();
        promoted.Name.Should().Be("Second");
        promoted.PreservedXml.Should().Be(Extra);
        plan.Options.AdditionalSeriesTrendlinesXml.Should().BeEmpty();
        var edited = ChartTrendlineXmlEditor.Update(Extra, promoted with { ShowRSquared = true });
        ChartTrendlineXmlReader.Read(edited, 0)!.ShowRSquared.Should().BeTrue();
        XDocument.Parse(edited).Descendants(XName.Get("custom", "urn:test")).Single().Value.Should().Be("keep");
    }

    [Fact]
    public void DeleteAndPaneEditsAddressOnlyTheSelectedAdditionalTrendline()
    {
        var chart = ChartWithExtras();
        var selected = ChartElementRef.ForTrendline(0, 1);
        var delete = ChartElementCommandPlanner.PlanDelete(chart, selected);
        delete.Options!.AdditionalSeriesTrendlinesXml.Should().BeEmpty();
        delete.Options.SeriesTrendlines.Should().BeNull();
        var edit = ChartFormatPanePlanner.Plan(chart, selected, ChartFormatPanePlanner.RowTrendlineRSquared, "true")!;
        ChartTrendlineXmlReader.Read(edit.AdditionalSeriesTrendlinesXml!.Single().RawXml, 0)!.ShowRSquared.Should().BeTrue();
        edit.SeriesTrendlines.Should().BeNull();
    }

    [Fact]
    public void LayoutCarriesTheAdditionalTrendlineOrdinal()
    {
        var chart = ChartWithExtras();
        var request = Request(chart, ["A", "B", "C", "D"], [Series(0, "S", 1, 4, 2, 8)], new PlotRect(50, 40, 300, 200));
        var layout = ChartLayoutEngine.Layout(request);
        layout.Series[0].Trendline!.TrendlineIndex.Should().Be(0);
        layout.Series[0].AdditionalTrendlines.Single().TrendlineIndex.Should().Be(1);
        var map = ChartElementMapPlanner.Plan(chart, layout, 400, 300, request.TextMeasurer, individualTrendlines: true);
        map.GetHighlightBounds(ChartElementRef.ForTrendline(0, 1)).Should().ContainSingle();
        var points = layout.Series[0].Trendline!.Points;
        var midpoint = new LayoutPoint((points[0].X + points[^1].X) / 2, (points[0].Y + points[^1].Y) / 2);
        map.HitTest(midpoint).Should().Be(ChartElementRef.ForTrendline(0, 1));
    }
}
