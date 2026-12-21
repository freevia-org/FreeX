using System.Globalization;
using System.Reflection;
using FluentAssertions;
using FreeX.App.UI;
using FreeX.Core.Model;
using OxyPlot;
using OxyPlot.Annotations;
using OxyPlot.Axes;
using OxyPlot.Legends;
using OxyPlot.Series;

namespace FreeX.App.UI.Tests;

public sealed partial class ChartRendererTests
{
    [Theory]
    [InlineData(ChartBlankDisplayMode.Gap, 3, true, false)]
    [InlineData(ChartBlankDisplayMode.Span, 2, false, false)]
    [InlineData(ChartBlankDisplayMode.Zero, 3, false, true)]
    public void LineRenderer_HonorsBlankDisplayMode(
        ChartBlankDisplayMode blankDisplayMode,
        int expectedPointCount,
        bool expectedGapPoint,
        bool expectedZeroPoint)
    {
        var sheetId = SheetId.New();
        var chart = new ChartModel
        {
            Type = ChartType.Line,
            BlankDisplayMode = blankDisplayMode,
            DataRange = new GridRange(new CellAddress(sheetId, 1, 1), new CellAddress(sheetId, 4, 2))
        };

        var model = BuildPlotModel(chart, new ViewportModel(
            [
                Cell(1, 1, "Category"),
                Cell(1, 2, "Sales"),
                Cell(2, 1, "A"),
                Cell(2, 2, "10"),
                Cell(3, 1, "B"),
                Cell(3, 2, ""),
                Cell(4, 1, "C"),
                Cell(4, 2, "30")
            ],
            [],
            []));

        var series = model.Series.Should().ContainSingle().Which.Should().BeOfType<LineSeries>().Subject;
        series.Points.Should().HaveCount(expectedPointCount);
        series.Points.Any(point => double.IsNaN(point.Y)).Should().Be(expectedGapPoint);
        series.Points.Any(point => point.X == 1 && point.Y == 0).Should().Be(expectedZeroPoint);
    }

    [Theory]
    [InlineData(ChartBlankDisplayMode.Gap, 3, true, false)]
    [InlineData(ChartBlankDisplayMode.Span, 2, false, false)]
    [InlineData(ChartBlankDisplayMode.Zero, 3, false, true)]
    public void AreaRenderer_HonorsBlankDisplayMode(
        ChartBlankDisplayMode blankDisplayMode,
        int expectedPointCount,
        bool expectedGapPoint,
        bool expectedZeroPoint)
    {
        var sheetId = SheetId.New();
        var chart = new ChartModel
        {
            Type = ChartType.Area,
            BlankDisplayMode = blankDisplayMode,
            DataRange = new GridRange(new CellAddress(sheetId, 1, 1), new CellAddress(sheetId, 4, 2))
        };

        var model = BuildPlotModel(chart, new ViewportModel(
            [
                Cell(1, 1, "Category"),
                Cell(1, 2, "Sales"),
                Cell(2, 1, "A"),
                Cell(2, 2, "10"),
                Cell(3, 1, "B"),
                Cell(3, 2, ""),
                Cell(4, 1, "C"),
                Cell(4, 2, "30")
            ],
            [],
            []));

        var series = model.Series.Should().ContainSingle().Which.Should().BeOfType<AreaSeries>().Subject;
        series.Points.Should().HaveCount(expectedPointCount);
        series.Points.Any(point => double.IsNaN(point.Y)).Should().Be(expectedGapPoint);
        series.Points.Any(point => point.X == 1 && point.Y == 0).Should().Be(expectedZeroPoint);
    }

    [Fact]
    public void ColumnRenderer_HonorsBlankDisplayAsZero()
    {
        var sheetId = SheetId.New();
        var chart = new ChartModel
        {
            Type = ChartType.Column,
            BlankDisplayMode = ChartBlankDisplayMode.Zero,
            DataRange = new GridRange(new CellAddress(sheetId, 1, 1), new CellAddress(sheetId, 4, 2))
        };

        var model = BuildPlotModel(chart, new ViewportModel(
            [
                Cell(1, 1, "Category"),
                Cell(1, 2, "Sales"),
                Cell(2, 1, "A"),
                Cell(2, 2, "10"),
                Cell(3, 1, "B"),
                Cell(3, 2, ""),
                Cell(4, 1, "C"),
                Cell(4, 2, "30")
            ],
            [],
            []));

        var series = model.Series.Should().ContainSingle().Which.Should().BeAssignableTo<RectangleBarSeries>().Subject;
        series.Items.Should().HaveCount(3);
        series.Items.Should().Contain(item => item.X0 == 0.8432601880877743 && item.X1 == 1.1567398119122257 && item.Y0 == 0 && item.Y1 == 0,
            "an implicit clustered column uses Excel's native gapWidth=219 geometry");
    }

    [Fact]
    public void BarRenderer_HonorsBlankDisplayAsZero()
    {
        var sheetId = SheetId.New();
        var chart = new ChartModel
        {
            Type = ChartType.Bar,
            BlankDisplayMode = ChartBlankDisplayMode.Zero,
            DataRange = new GridRange(new CellAddress(sheetId, 1, 1), new CellAddress(sheetId, 4, 2))
        };

        var model = BuildPlotModel(chart, new ViewportModel(
            [
                Cell(1, 1, "Category"),
                Cell(1, 2, "Sales"),
                Cell(2, 1, "A"),
                Cell(2, 2, "10"),
                Cell(3, 1, "B"),
                Cell(3, 2, ""),
                Cell(4, 1, "C"),
                Cell(4, 2, "30")
            ],
            [],
            []));

        var series = model.Series.Should().ContainSingle().Which.Should().BeAssignableTo<BarSeries>().Subject;
        series.Items.Should().HaveCount(3);
        series.Items.Should().Contain(item => item.Value == 0);
    }

    [Fact]
    public void ColumnRenderer_AddsChartDataTableAnnotations()
    {
        var sheetId = SheetId.New();
        var chart = new ChartModel
        {
            Type = ChartType.Column,
            DataRange = new GridRange(new CellAddress(sheetId, 1, 1), new CellAddress(sheetId, 3, 3)),
            DataTable = new ChartDataTableModel
            {
                ShowHorizontalBorder = true,
                ShowVerticalBorder = true,
                ShowOutline = true
            }
        };

        var model = BuildPlotModel(chart, new ViewportModel(
            [
                Cell(1, 1, "Quarter"),
                Cell(1, 2, "North"),
                Cell(1, 3, "South"),
                Cell(2, 1, "Q1"),
                Cell(2, 2, "10"),
                Cell(2, 3, "20"),
                Cell(3, 1, "Q2"),
                Cell(3, 2, "30"),
                Cell(3, 3, "40")
            ],
            [],
            []));

        // Excel's series-by-category table: one row per series, one column per category, and the
        // header row of category names replaces the category axis labels.
        var table = model.Annotations.OfType<ChartDataTableAnnotation>().Should().ContainSingle().Subject;
        table.Rows.Should().BeEquivalentTo(
            new[]
            {
                new[] { "", "Q1", "Q2" },
                new[] { "North", "10", "30" },
                new[] { "South", "20", "40" }
            },
            options => options.WithStrictOrdering());
        table.LegendKeys.Should().BeEmpty();
        table.ShowOutline.Should().BeTrue();
        table.ShowHorizontalBorder.Should().BeTrue();
        table.ShowVerticalBorder.Should().BeTrue();
        model.Axes.Single(axis => axis.Position == AxisPosition.Bottom).TextColor.Should().Be(OxyColors.Transparent);
        model.PlotMargins.Bottom.Should().BeGreaterThanOrEqualTo(table.TableHeight);
    }

    [Fact]
    public void BarRenderer_KeepsValueAxisLabelsAndPutsDataTableBelowThem()
    {
        var sheetId = SheetId.New();
        var chart = new ChartModel
        {
            Type = ChartType.Bar,
            DataRange = new GridRange(new CellAddress(sheetId, 1, 1), new CellAddress(sheetId, 3, 2)),
            DataTable = new ChartDataTableModel()
        };

        var model = BuildPlotModel(chart, new ViewportModel(
            [
                Cell(1, 1, "Quarter"),
                Cell(1, 2, "North"),
                Cell(2, 1, "Q1"),
                Cell(2, 2, "10"),
                Cell(3, 1, "Q2"),
                Cell(3, 2, "30")
            ],
            [],
            []));

        var table = model.Annotations.OfType<ChartDataTableAnnotation>().Should().ContainSingle().Subject;
        table.Rows[1].Should().Equal("North", "10", "30");
        table.TopOffset.Should().BeGreaterThan(0, "the bottom value axis keeps its labels above the table");
        model.Axes.Where(axis => axis.Position == AxisPosition.Bottom)
            .Should().OnlyContain(axis => axis.TextColor != OxyColors.Transparent);
    }

    [Fact]
    public void ChartDataTableAnnotations_BuildRowsWithoutListJoinPipelines()
    {
        var source = AppUiSourceTestSupport.ReadAppUiSources("ChartRenderer.Annotations.cs");
        var dataTableAnnotations = source[
            source.IndexOf("private static void AddChartDataTableAnnotations", StringComparison.Ordinal)..
            source.IndexOf("private static int AppendChartDataTablePart", StringComparison.Ordinal)];

        dataTableAnnotations.Should().Contain("var textBuilder = new StringBuilder();");
        dataTableAnnotations.Should().Contain("AppendChartDataTablePart(");
        dataTableAnnotations.Should().Contain("AddChartDataTableAnnotation(");
        dataTableAnnotations.Should().NotContain("new List<string>");
        dataTableAnnotations.Should().NotContain("string.Join(");
    }

    [Fact]
    public void ColumnRenderer_AppliesChartDataTableDirectStyle()
    {
        var sheetId = SheetId.New();
        var chart = new ChartModel
        {
            Type = ChartType.Column,
            DataRange = new GridRange(new CellAddress(sheetId, 1, 1), new CellAddress(sheetId, 2, 2)),
            DataTable = new ChartDataTableModel
            {
                ShowOutline = true,
                FillColor = new CellColor(255, 242, 204),
                BorderColor = new CellColor(191, 144, 0),
                BorderThickness = 2.5,
                TextColor = new CellColor(112, 48, 160),
                FontSize = 11.5
            }
        };

        var model = BuildPlotModel(chart, new ViewportModel(
            [
                Cell(1, 1, "Quarter"),
                Cell(1, 2, "North"),
                Cell(2, 1, "Q1"),
                Cell(2, 2, "10")
            ],
            [],
            []));

        var table = model.Annotations.OfType<ChartDataTableAnnotation>().Should().ContainSingle().Subject;
        table.Fill.Should().Be(OxyColor.FromRgb(255, 242, 204));
        table.Stroke.Should().Be(OxyColor.FromRgb(191, 144, 0));
        table.StrokeThickness.Should().Be(2.5);
        table.TextColor.Should().Be(OxyColor.FromRgb(112, 48, 160));
        table.FontSize.Should().Be(11.5);
    }

    [Fact]
    public void ColumnRenderer_AddsLegendKeysToChartDataTableWhenRequested()
    {
        var sheetId = SheetId.New();
        var chart = new ChartModel
        {
            Type = ChartType.Column,
            DataRange = new GridRange(new CellAddress(sheetId, 1, 1), new CellAddress(sheetId, 2, 3)),
            DataTable = new ChartDataTableModel
            {
                ShowLegendKeys = true
            }
        };

        var model = BuildPlotModel(chart, new ViewportModel(
            [
                Cell(1, 1, "Quarter"),
                Cell(1, 2, "North"),
                Cell(1, 3, "South"),
                Cell(2, 1, "Q1"),
                Cell(2, 2, "10"),
                Cell(2, 3, "20")
            ],
            [],
            []));

        // The legend key sits in front of each series name, in the table's first column.
        var table = model.Annotations.OfType<ChartDataTableAnnotation>().Should().ContainSingle().Subject;
        table.Rows.Select(row => row[0]).Should().Equal("", "* North", "* South");
        table.LegendKeys.Should().BeEquivalentTo(new Dictionary<int, int> { [1] = 0, [2] = 1 });
    }
}
