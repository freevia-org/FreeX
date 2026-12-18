using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

public sealed class CrossSheetMoveChartFormulaTests
{
    private static GridRange Range(SheetId id, uint startRow, uint startCol, uint endRow, uint endCol) =>
        new(new CellAddress(id, startRow, startCol), new CellAddress(id, endRow, endCol));

    [Fact]
    public void CrossSheetMove_RewritesEveryModeledChartReference_AndUndoRestoresExactValues()
    {
        XNamespace chartXml = "http://schemas.openxmlformats.org/drawingml/2006/chart";
        var workbook = new Workbook("chart move");
        var source = workbook.AddSheet("Source");
        var destination = workbook.AddSheet("Destination Sheet");
        var dashboard = workbook.AddSheet("Dashboard");
        var context = new TestCommandContext(workbook);

        source.SetCell(new CellAddress(source.Id, 2, 2), Cell.FromValue(new NumberValue(1)));
        source.SetCell(new CellAddress(source.Id, 3, 3), Cell.FromValue(new NumberValue(2)));
        var originalMultiLevelXml = new XElement(chartXml + "cat",
            new XElement(chartXml + "multiLvlStrRef",
                new XElement(chartXml + "f", "Source!$C$2:$C$3")))
            .ToString(SaveOptions.DisableFormatting);
        var originalAdditionalErrorBarXml = new XElement(chartXml + "errBars",
            new XElement(chartXml + "plus",
                new XElement(chartXml + "numRef",
                    new XElement(chartXml + "f", "Source!$B$2:$B$3"))),
            new XElement(chartXml + "minus",
                new XElement(chartXml + "numRef",
                    new XElement(chartXml + "f", "Source!$C$2:$C$3"))))
            .ToString(SaveOptions.DisableFormatting);
        var chart = new ChartModel
        {
            VerbatimSeriesFormulas =
            [
                new ChartSeriesVerbatimFormulas(
                    SeriesIndex: 0,
                    ValFormula: "Source!$B$2:$B$3",
                    CatFormula: "Source!$C$2:$C$3",
                    TxFormula: "Source!$B$2",
                    BubbleSizeFormula: "Source!$C$2:$C$3")
            ],
            SeriesNameOverrides = [new ChartSeriesNameOverride(0, "Source!$B$2")],
            StockVolumeNameFormula = "Source!$B$2",
            SeriesRangeDataLabels =
            [
                new ChartSeriesRangeDataLabels(
                    SeriesIndex: 0,
                    Formula: "Source!$C$2:$C$3",
                    PointCount: 2,
                    Points: [new ChartRangeDataLabelPoint(0, "one"), new ChartRangeDataLabelPoint(1, "two")])
            ],
            ErrorBarPlusRangeFormula = "Source!$B$2:$B$3",
            ErrorBarMinusRangeFormula = "Source!$C$2:$C$3",
            SeriesErrorBars =
            [
                new ChartSeriesErrorBars
                {
                    SeriesIndex = 0,
                    PlusRangeFormula = "Source!$B$2:$B$3",
                    MinusRangeFormula = "Source!$C$2:$C$3"
                }
            ],
            MultiLevelCategoryXml = [new ChartSeriesRawXmlEntry(0, originalMultiLevelXml)],
            AdditionalSeriesErrorBarsXml = [new ChartSeriesRawXmlEntry(0, originalAdditionalErrorBarXml)]
        };
        dashboard.Charts.Add(chart);

        var command = new MoveRangeCommand(
            source.Id,
            Range(source.Id, 2, 2, 3, 3),
            new CellAddress(destination.Id, 5, 4));

        command.Apply(context).Success.Should().BeTrue();
        chart.StockVolumeNameFormula.Should().Be("'Destination Sheet'!$D$5");

        chart.VerbatimSeriesFormulas.Should().ContainSingle().Which.Should().Be(
            new ChartSeriesVerbatimFormulas(
                0,
                "'Destination Sheet'!$D$5:$D$6",
                "'Destination Sheet'!$E$5:$E$6",
                "'Destination Sheet'!$D$5",
                "'Destination Sheet'!$E$5:$E$6"));
        chart.SeriesNameOverrides.Should().ContainSingle().Which.Formula.Should().Be("'Destination Sheet'!$D$5");
        chart.SeriesRangeDataLabels.Should().ContainSingle().Which.Should().Be(
            new ChartSeriesRangeDataLabels(
                0,
                "'Destination Sheet'!$E$5:$E$6",
                2,
                [new ChartRangeDataLabelPoint(0, "one"), new ChartRangeDataLabelPoint(1, "two")]));
        chart.ErrorBarPlusRangeFormula.Should().Be("'Destination Sheet'!$D$5:$D$6");
        chart.ErrorBarMinusRangeFormula.Should().Be("'Destination Sheet'!$E$5:$E$6");
        chart.SeriesErrorBars.Should().ContainSingle().Which.Should().BeEquivalentTo(
            new ChartSeriesErrorBars
            {
                SeriesIndex = 0,
                PlusRangeFormula = "'Destination Sheet'!$D$5:$D$6",
                MinusRangeFormula = "'Destination Sheet'!$E$5:$E$6"
            });
        var rewrittenMultiLevelXml = chart.MultiLevelCategoryXml.Should().ContainSingle().Which.RawXml;
        XElement.Parse(rewrittenMultiLevelXml).Descendants(chartXml + "f").Single().Value
            .Should().Be("'Destination Sheet'!$E$5:$E$6");
        var rewrittenAdditionalErrorBarXml = chart.AdditionalSeriesErrorBarsXml.Should().ContainSingle().Which.RawXml;
        XElement.Parse(rewrittenAdditionalErrorBarXml).Descendants(chartXml + "f").Select(formula => formula.Value)
            .Should().Equal("'Destination Sheet'!$D$5:$D$6", "'Destination Sheet'!$E$5:$E$6");

        command.Revert(context);
        chart.StockVolumeNameFormula.Should().Be("Source!$B$2");

        chart.VerbatimSeriesFormulas.Should().ContainSingle().Which.Should().Be(
            new ChartSeriesVerbatimFormulas(0, "Source!$B$2:$B$3", "Source!$C$2:$C$3", "Source!$B$2", "Source!$C$2:$C$3"));
        chart.SeriesNameOverrides.Should().ContainSingle().Which.Formula.Should().Be("Source!$B$2");
        chart.SeriesRangeDataLabels.Should().ContainSingle().Which.Formula.Should().Be("Source!$C$2:$C$3");
        chart.ErrorBarPlusRangeFormula.Should().Be("Source!$B$2:$B$3");
        chart.ErrorBarMinusRangeFormula.Should().Be("Source!$C$2:$C$3");
        chart.SeriesErrorBars.Should().ContainSingle().Which.Should().BeEquivalentTo(
            new ChartSeriesErrorBars
            {
                SeriesIndex = 0,
                PlusRangeFormula = "Source!$B$2:$B$3",
                MinusRangeFormula = "Source!$C$2:$C$3"
            });
        chart.MultiLevelCategoryXml.Should().ContainSingle().Which.RawXml.Should().Be(originalMultiLevelXml);
        chart.AdditionalSeriesErrorBarsXml.Should().ContainSingle().Which.RawXml.Should().Be(originalAdditionalErrorBarXml);
    }

    [Fact]
    public void CrossSheetMove_RewritesOnlyMovedAreasInsideParenthesizedUnion()
    {
        var workbook = new Workbook("chart union move");
        var source = workbook.AddSheet("Source, Data");
        var destination = workbook.AddSheet("Destination Sheet");
        var dashboard = workbook.AddSheet("Dashboard");
        var context = new TestCommandContext(workbook);
        source.SetCell(new CellAddress(source.Id, 2, 2), Cell.FromValue(new NumberValue(1)));

        var chart = new ChartModel
        {
            VerbatimSeriesFormulas =
            [
                new ChartSeriesVerbatimFormulas(
                    0,
                    "=('Source, Data'!$B$2:$B$3,'Source, Data'!$D$2:$D$3)",
                    null,
                    null)
            ]
        };
        dashboard.Charts.Add(chart);

        var command = new MoveRangeCommand(
            source.Id,
            Range(source.Id, 2, 2, 3, 2),
            new CellAddress(destination.Id, 5, 4));
        command.Apply(context).Success.Should().BeTrue();

        chart.VerbatimSeriesFormulas!.Single().ValFormula.Should().Be(
            "=('Destination Sheet'!$D$5:$D$6,'Source, Data'!$D$2:$D$3)");

        command.Revert(context);
        chart.VerbatimSeriesFormulas!.Single().ValFormula
            .Should().Be("=('Source, Data'!$B$2:$B$3,'Source, Data'!$D$2:$D$3)");
    }

    [Fact]
    public void CrossSheetMove_ResolvesUnqualifiedChartFormulasAgainstTheirHostingSheet()
    {
        var workbook = new Workbook("chart host move");
        var source = workbook.AddSheet("Source");
        var destination = workbook.AddSheet("Destination Sheet");
        var other = workbook.AddSheet("Other");
        var context = new TestCommandContext(workbook);
        source.SetCell(new CellAddress(source.Id, 2, 2), Cell.FromValue(new NumberValue(1)));

        var sourceHostedChart = new ChartModel
        {
            VerbatimSeriesFormulas = [new ChartSeriesVerbatimFormulas(0, "$B$2:$B$3", null, null)]
        };
        var otherHostedChart = new ChartModel
        {
            VerbatimSeriesFormulas = [new ChartSeriesVerbatimFormulas(0, "$B$2:$B$3", null, null)],
            SeriesNameOverrides = [new ChartSeriesNameOverride(0, "$B$2")],
            SeriesRangeDataLabels = [new ChartSeriesRangeDataLabels(0, "$B$2:$B$3", 2, [])],
            ErrorBarPlusRangeFormula = "$B$2:$B$3",
            ErrorBarMinusRangeFormula = "$B$2",
            SeriesErrorBars =
            [
                new ChartSeriesErrorBars
                {
                    SeriesIndex = 0,
                    PlusRangeFormula = "$B$2:$B$3",
                    MinusRangeFormula = "$B$2"
                }
            ],
            MultiLevelCategoryXml =
            [
                new ChartSeriesRawXmlEntry(
                    0,
                    "<c:cat xmlns:c=\"http://schemas.openxmlformats.org/drawingml/2006/chart\"><c:multiLvlStrRef><c:f>$B$2:$B$3</c:f></c:multiLvlStrRef></c:cat>")
            ],
            AdditionalSeriesErrorBarsXml =
            [
                new ChartSeriesRawXmlEntry(
                    0,
                    "<c:errBars xmlns:c=\"http://schemas.openxmlformats.org/drawingml/2006/chart\"><c:plus><c:numRef><c:f>$B$2:$B$3</c:f></c:numRef></c:plus></c:errBars>")
            ]
        };
        source.Charts.Add(sourceHostedChart);
        other.Charts.Add(otherHostedChart);

        var command = new MoveRangeCommand(
            source.Id,
            Range(source.Id, 2, 2, 3, 2),
            new CellAddress(destination.Id, 5, 4));
        command.Apply(context).Success.Should().BeTrue();

        sourceHostedChart.VerbatimSeriesFormulas!.Single().ValFormula
            .Should().Be("'Destination Sheet'!$D$5:$D$6");
        otherHostedChart.VerbatimSeriesFormulas!.Single().ValFormula.Should().Be("$B$2:$B$3");
        otherHostedChart.SeriesNameOverrides.Single().Formula.Should().Be("$B$2");
        otherHostedChart.SeriesRangeDataLabels.Single().Formula.Should().Be("$B$2:$B$3");
        otherHostedChart.ErrorBarPlusRangeFormula.Should().Be("$B$2:$B$3");
        otherHostedChart.ErrorBarMinusRangeFormula.Should().Be("$B$2");
        otherHostedChart.SeriesErrorBars.Single().PlusRangeFormula.Should().Be("$B$2:$B$3");
        otherHostedChart.SeriesErrorBars.Single().MinusRangeFormula.Should().Be("$B$2");
        otherHostedChart.MultiLevelCategoryXml.Single().RawXml.Should().Contain("$B$2:$B$3");
        otherHostedChart.AdditionalSeriesErrorBarsXml.Single().RawXml.Should().Contain("$B$2:$B$3");

        command.Revert(context);
        sourceHostedChart.VerbatimSeriesFormulas!.Single().ValFormula.Should().Be("$B$2:$B$3");
        otherHostedChart.VerbatimSeriesFormulas!.Single().ValFormula.Should().Be("$B$2:$B$3");
    }
}
