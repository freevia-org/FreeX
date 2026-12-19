using FluentAssertions;
using FreeX.App.Presentation.Charts;
using FreeX.App.Presentation.PageLayout;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.PageLayout;

public sealed class PrintDoughnutRingOverlayTests
{
    [Theory]
    [InlineData(ChartType.Doughnut, 4)]
    [InlineData(ChartType.Pie, 2)]
    [InlineData(ChartType.ThreeDPie, 2)]
    public void Build_PieFamilyUsesVisibleRingsAndEachSeriesTotal(ChartType type, int expectedLabels)
    {
        var overlays = Build(type);
        var labels = overlays.Where(x => x.Role == PrintChartTextOverlayRole.DataLabel).ToArray();
        labels.Should().HaveCount(expectedLabels);
        labels.Select(x => x.Text).Should().Contain("Alpha, 25%").And.Contain("Beta, 75%");
        if (type == ChartType.Doughnut)
            labels.Select(x => x.Text).Should().Contain("Alpha, 50%").And.Contain("Beta, 50%");
        overlays.Where(x => x.Role == PrintChartTextOverlayRole.LegendEntry)
            .Select(x => x.Text).Should().Equal("Alpha", "Beta");
    }

    [Fact]
    public void Build_DoughnutLabelsUseDifferentRingRadii()
    {
        var labels = Build(ChartType.Doughnut)
            .Where(x => x.Role == PrintChartTextOverlayRole.DataLabel).ToArray();
        // Compare distances from the plot center with a right-side legend.
        const double centerX = 380;
        const double centerY = 237.6;
        double Radius(PrintChartTextOverlayPlan label)
        {
            var x = label.X + label.Text.Length / 2.0 - centerX;
            var y = label.Y + label.FontSize / 2 - centerY;
            return Math.Sqrt(x * x + y * y);
        }
        var inner = Radius(labels.Single(x => x.Text == "Alpha, 25%"));
        var outer = Radius(labels.Single(x => x.Text == "Alpha, 50%"));
        outer.Should().BeGreaterThan(inner);
    }

    [Fact]
    public void Build_EmptyFirstSeriesStillReservesItsRingAndPieDoesNotUseTheSecondSeries()
    {
        var doughnut = Build(ChartType.Doughnut, emptyFirst: true);
        doughnut.Where(x => x.Role == PrintChartTextOverlayRole.DataLabel)
            .Select(x => x.Text).Should().Equal("Alpha, 50%", "Beta, 50%");
        doughnut.Where(x => x.Role == PrintChartTextOverlayRole.LegendEntry)
            .Select(x => x.Text).Should().Equal("Alpha", "Beta");
        Build(ChartType.Pie, emptyFirst: true)
            .Where(x => x.Role == PrintChartTextOverlayRole.DataLabel).Should().BeEmpty();

        var outer = doughnut.Single(x => x.Text == "Alpha, 50%");
        var singleRing = Build(ChartType.Doughnut, singleSeries: true);
        var single = singleRing.Single(x => x.Text == "Alpha, 50%");
        outer.X.Should().BeApproximately(single.X, 0.0001);
        outer.Y.Should().BeApproximately(single.Y, 0.0001);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Build_DoughnutUsesEmbeddedOrLiveSeriesAndOmitsHiddenSources(bool live)
    {
        var sheet = SheetId.New();
        var chart = new ChartModel
        {
            Type = ChartType.Doughnut,
            DataRange = new GridRange(new CellAddress(sheet, 1, 1), new CellAddress(sheet, 1, 1)),
            ShowDataLabels = true,
            ShowDataLabelCategoryName = true,
            ShowDataLabelPercentage = true,
            ShowDataLabelValue = false,
            EmbeddedSeriesData =
            [
                new(0, "Inner", ["Alpha", "Beta"], [1, 3]),
                new(1, "Outer", ["Alpha", "Beta"], [2, 2])
            ]
        };
        IReadOnlyDictionary<int, ChartSeriesValueData>? values = live
            ? new Dictionary<int, ChartSeriesValueData>
            {
                [0] = new([1, 3], null, ["Alpha", "Beta"]),
                [1] = new([2, 2], null, ["Alpha", "Beta"]),
                [2] = new([9, 1], null, ["Hidden", "Hidden"], SourceVisible: false)
            }
            : null;
        var overlays = PrintChartTextOverlayPlanner.Build(chart, WorkbookTheme.Office, new LayoutRect(0, 0, 800, 480),
            null, new Dictionary<(uint Row, uint Col), DisplayCell>(), (text, _) => new(text.Length, text.Length),
            dataSheet: null, liveSeries: values);
        overlays.Where(x => x.Role == PrintChartTextOverlayRole.DataLabel).Select(x => x.Text)
            .Should().Equal("Alpha, 25%", "Beta, 75%", "Alpha, 50%", "Beta, 50%");
    }

    private static IReadOnlyList<PrintChartTextOverlayPlan> Build(ChartType type, bool emptyFirst = false, bool singleSeries = false)
    {
        var sheet = SheetId.New();
        var chart = new ChartModel
        {
            Type = type,
            DataRange = new GridRange(new CellAddress(sheet, 30, 30), new CellAddress(sheet, 32, 32)),
            DoughnutHoleSize = 0.4,
            ShowLegend = true,
            LegendPosition = ChartLegendPosition.Right,
            ShowDataLabels = true,
            ShowDataLabelCategoryName = true,
            ShowDataLabelValue = false,
            ShowDataLabelPercentage = true,
            DataLabelPosition = ChartDataLabelPosition.Center
        };
        ChartDataCell Cell(uint r, uint c, string text, ScalarValue? value = null) => new(sheet, r, c, text, value);
        ChartDataCell[] cells =
        [
            Cell(30, 30, "Category"), Cell(30, 31, "Inner"), Cell(30, 32, "Outer"),
            Cell(31, 30, "Alpha"), Cell(31, 31, emptyFirst ? "" : singleSeries ? "2" : "1", emptyFirst ? null : new NumberValue(singleSeries ? 2 : 1)), Cell(31, 32, "2", new NumberValue(2)),
            Cell(32, 30, "Beta"), Cell(32, 31, emptyFirst ? "" : singleSeries ? "2" : "3", emptyFirst ? null : new NumberValue(singleSeries ? 2 : 3)), Cell(32, 32, "2", new NumberValue(2))
        ];
        if (singleSeries)
            chart.DataRange = new GridRange(new CellAddress(sheet, 30, 30), new CellAddress(sheet, 32, 31));
        return PrintChartTextOverlayPlanner.Build(chart, WorkbookTheme.Office, new LayoutRect(24, 24, 800, 480),
            cells, new Dictionary<(uint Row, uint Col), DisplayCell>(), (text, _) => new(text.Length, text.Length), dataSheet: null);
    }
}
