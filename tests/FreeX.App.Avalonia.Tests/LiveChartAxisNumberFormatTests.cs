using Avalonia.Controls;
using Avalonia.Headless;
using FreeX.App.Avalonia.Charts;
using FreeX.App.Presentation.Charts;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class LiveChartAxisNumberFormatTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public async Task LinkedAxisUpdatesFromSourceStyleWithoutChangingSavedChart()
    {
        await Session.Dispatch(() =>
        {
            var workbook = new Workbook("Linked axis");
            var sheet = workbook.AddSheet("Data");
            sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(0.25));
            var percent = workbook.RegisterStyle(new CellStyle { NumberFormat = "0.00%" });
            sheet.GetCell(2, 2)!.StyleId = percent;
            var chart = new ChartModel
            {
                Type = ChartType.Column, DataRange = GridRange.Parse("A1:B3", sheet.Id),
                YAxisNumberFormatSourceLinked = true, ShowLegend = false
            };
            ChartLayoutRequest Project()
            {
                var request = new ChartLayoutRequest
                {
                    Chart = chart, Categories = ["A", "B"],
                    Series = [new ChartSeriesData { SeriesIndex = 0, Values = [0.25, 0.5] }],
                    PlotArea = new PlotRect(40, 20, 300, 180), TextMeasurer = new AvaloniaTextMeasurer()
                };
                return LiveChartRangeDataLabelResolver.Apply(workbook, request, sheet.Id);
            }
            var projected = Project();
            Assert.Equal("0.00%", projected.Chart.YAxisNumberFormatCode);
            var layout = ChartLayoutEngine.Layout(projected);
            var canvas = new AvaloniaChartRenderer(projected.Chart, workbook.Theme).Render(layout, 400, 250);
            Assert.Contains(canvas.Children.OfType<TextBlock>(), label => label.Text?.Contains('%') == true);
            Assert.Null(chart.YAxisNumberFormatCode);

            sheet.GetCell(2, 2)!.StyleId = workbook.RegisterStyle(new CellStyle { NumberFormat = "0.000" });
            Assert.Equal("0.000", Project().Chart.YAxisNumberFormatCode);
            chart.YAxisNumberFormatSourceLinked = false;
            chart.YAxisNumberFormatCode = "0.0";
            Assert.Equal("0.0", Project().Chart.YAxisNumberFormatCode);
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task LinkedDateAxisUsesCurrentCategoryCellFormat(bool transposed, bool referenced)
    {
        await Session.Dispatch(() =>
        {
            var workbook = new Workbook("Linked dates");
            var host = workbook.AddSheet("Host");
            var data = referenced ? workbook.AddSheet("Dates") : host;
            var address = referenced ? new CellAddress(data.Id, 2, 1)
                : transposed ? new CellAddress(data.Id, 1, 2) : new CellAddress(data.Id, 2, 1);
            data.SetCell(address, new NumberValue(new DateTime(2026, 1, 1).ToOADate()));
            data.GetCell(address.Row, address.Col)!.StyleId = workbook.RegisterStyle(new CellStyle { NumberFormat = "yyyy-MM-dd" });
            var chart = new ChartModel
            {
                Type = ChartType.Line, DataRange = GridRange.Parse("A1:C4", host.Id),
                SeriesInRows = transposed, XAxisIsDateAxis = true, XAxisNumberFormatSourceLinked = true,
                XAxisMajorTimeUnit = ChartDateAxisUnit.Months, XAxisMajorUnit = 1,
                VerbatimSeriesFormulas = referenced ? [new(0, "Dates!$B$2:$B$3", "Dates!$A$2:$A$3", null)] : null
            };
            ChartLayoutRequest Request() => new()
            {
                Chart = chart, Categories = ["2026-01-01", "2026-04-01"],
                CategoryDatePositions = [new DateTime(2026, 1, 1).ToOADate(), new DateTime(2026, 4, 1).ToOADate()],
                Series = [new ChartSeriesData { SeriesIndex = 0, Values = [1, 2] }],
                PlotArea = new PlotRect(40, 20, 300, 180), TextMeasurer = new AvaloniaTextMeasurer()
            };
            var projected = LiveChartAxisNumberFormatResolver.Apply(workbook, Request());
            Assert.Equal("yyyy-MM-dd", projected.Chart.XAxisNumberFormatCode);
            var ticks = ChartLayoutEngine.Layout(projected).CategoryAxis!.Ticks.Where(tick => tick.DrawTickMark).ToArray();
            Assert.NotEmpty(ticks);
            Assert.All(ticks, tick => Assert.Equal(DateTime.FromOADate(tick.Value).ToString("yyyy-MM-dd"), tick.Label));
            Assert.Null(chart.XAxisNumberFormatCode);
            data.GetCell(address.Row, address.Col)!.StyleId = workbook.RegisterStyle(new CellStyle { NumberFormat = "mmm yyyy" });
            Assert.Equal("mmm yyyy", LiveChartAxisNumberFormatResolver.Apply(workbook, Request()).Chart.XAxisNumberFormatCode);
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task LinkedCategoryAxisFormatsCurrentNumericLabels(bool transposed, bool referenced)
    {
        await Session.Dispatch(() =>
        {
            var workbook = new Workbook("Linked categories");
            var host = workbook.AddSheet("Host");
            var data = referenced ? workbook.AddSheet("Data") : host;
            var first = referenced ? new CellAddress(data.Id, 2, 1)
                : transposed ? new CellAddress(data.Id, 1, 2) : new CellAddress(data.Id, 2, 1);
            var third = referenced ? new CellAddress(data.Id, 4, 1)
                : transposed ? new CellAddress(data.Id, 1, 4) : new CellAddress(data.Id, 4, 1);
            data.SetCell(first, new NumberValue(0.25));
            data.SetCell(third, new NumberValue(0.75));
            data.GetCell(first.Row, first.Col)!.StyleId = workbook.RegisterStyle(new CellStyle { NumberFormat = "0%" });
            var chart = new ChartModel
            {
                Type = ChartType.Column, DataRange = GridRange.Parse("A1:D4", host.Id),
                SeriesInRows = transposed, XAxisNumberFormatSourceLinked = true,
                XAxisNumberFormatCode = "0.000", ShowLegend = false,
                VerbatimSeriesFormulas = referenced ? [new(0, "Data!$B$2:$B$4", "Data!$A$2:$A$4", null)] : null
            };
            var request = new ChartLayoutRequest
            {
                Chart = chart, Categories = ["0.250", "0.750"], SourcePointIndexes = [0, 2],
                Series = [new ChartSeriesData { SeriesIndex = 0, Values = [1, 2] }],
                PlotArea = new PlotRect(40, 20, 300, 180), TextMeasurer = new AvaloniaTextMeasurer()
            };
            var projected = LiveChartRangeDataLabelResolver.Apply(workbook, request, host.Id);
            Assert.Equal(new[] { "25%", "75%" }, projected.Categories);
            Assert.Equal("0%", projected.Chart.XAxisNumberFormatCode);
            Assert.Equal("0.000", chart.XAxisNumberFormatCode);
            var labels = ChartLayoutEngine.Layout(projected).CategoryAxis!.Ticks.Select(tick => tick.Label);
            Assert.Contains("25%", labels);
            data.GetCell(first.Row, first.Col)!.StyleId = workbook.RegisterStyle(new CellStyle { NumberFormat = "0.00" });
            Assert.Equal(new[] { "0.25", "0.75" }, LiveChartAxisNumberFormatResolver.Apply(workbook, request).Categories);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task UnlinkedCategoryAxisUsesAuthoredFormatInsteadOfWorksheetFormat()
    {
        await Session.Dispatch(() =>
        {
            var workbook = new Workbook("Explicit category formats");
            var host = workbook.AddSheet("Host");
            var data = workbook.AddSheet("Data");
            data.SetCell(new CellAddress(data.Id, 2, 1), new NumberValue(0.25));
            data.SetCell(new CellAddress(data.Id, 3, 1), new TextValue("Other"));
            data.SetCell(new CellAddress(data.Id, 4, 1), new NumberValue(0.75));
            data.GetCell(2, 1)!.StyleId = workbook.RegisterStyle(new CellStyle { NumberFormat = "0%" });
            var chart = new ChartModel
            {
                Type = ChartType.Column, DataRange = GridRange.Parse("A1:B4", host.Id),
                XAxisNumberFormatSourceLinked = false, XAxisNumberFormatCode = "0.00",
                VerbatimSeriesFormulas = [new(0, "Data!$B$2:$B$4", "Data!$A$2:$A$4", null)]
            };
            var request = new ChartLayoutRequest
            {
                Chart = chart, Categories = ["25%", "Other", "0.75"],
                Series = [new ChartSeriesData { SeriesIndex = 0, Values = [1, 2, 3] }],
                PlotArea = new PlotRect(40, 20, 500, 180), TextMeasurer = new AvaloniaTextMeasurer()
            };
            var projected = LiveChartRangeDataLabelResolver.Apply(workbook, request, host.Id);
            Assert.Equal(new[] { "0.25", "Other", "0.75" }, projected.Categories);
            Assert.Contains(ChartLayoutEngine.Layout(projected).CategoryAxis!.Ticks, tick => tick.Label == "0.25");
            Assert.False(chart.XAxisNumberFormatSourceLinked);
            chart.XAxisNumberFormatSourceLinked = true;
            Assert.Equal(new[] { "25%", "Other", "75%" },
                LiveChartAxisNumberFormatResolver.Apply(workbook, request).Categories);
            Assert.Equal("0.00", chart.XAxisNumberFormatCode);
        }, CancellationToken.None);
    }

    [Fact]
    public void StockDateAxisUsesReferencedCategoryFormat()
    {
        var workbook = new Workbook("Stock dates");
        var host = workbook.AddSheet("Host");
        var data = workbook.AddSheet("Prices");
        data.SetCell(new CellAddress(data.Id, 2, 1), new NumberValue(new DateTime(2026, 1, 1).ToOADate()));
        data.GetCell(2, 1)!.StyleId = workbook.RegisterStyle(new CellStyle { NumberFormat = "dd-mmm" });
        var chart = new ChartModel
        {
            Type = ChartType.Stock, DataRange = GridRange.Parse("A1:D3", host.Id),
            XAxisNumberFormatSourceLinked = true,
            StockDataReferences = [new(StockChartDimension.Close, 0, "Prices!$D$2:$D$3",
                CategoryFormula: "Prices!$A$2:$A$3")]
        };
        var request = new ChartLayoutRequest
        {
            Chart = chart, Categories = [], Series = [],
            PlotArea = new PlotRect(0, 0, 200, 100), TextMeasurer = new AvaloniaTextMeasurer()
        };
        Assert.Equal("dd-mmm", LiveChartAxisNumberFormatResolver.Apply(workbook, request).Chart.XAxisNumberFormatCode);
        Assert.Null(chart.XAxisNumberFormatCode);
    }

    [Fact]
    public void SecondaryAxisUsesItsReferencedSeriesOnAnotherSheet()
    {
        var workbook = new Workbook("Linked axes");
        var host = workbook.AddSheet("Host");
        var data = workbook.AddSheet("Data");
        data.SetCell(new CellAddress(data.Id, 2, 2), new NumberValue(12));
        data.SetCell(new CellAddress(data.Id, 2, 3), new NumberValue(0.5));
        data.GetCell(2, 2)!.StyleId = workbook.RegisterStyle(new CellStyle { NumberFormat = "0.0" });
        data.GetCell(2, 3)!.StyleId = workbook.RegisterStyle(new CellStyle { NumberFormat = "0%" });
        var chart = new ChartModel
        {
            Type = ChartType.Column, DataRange = GridRange.Parse("A1:C3", host.Id),
            YAxisNumberFormatSourceLinked = true, SecondaryAxisNumberFormatSourceLinked = true,
            ShowSecondaryAxis = true,
            SecondaryAxisSeriesIndexes = [1],
            VerbatimSeriesFormulas = [new(0, "Data!$B$2:$B$3", null, null), new(1, "Data!$C$2:$C$3", null, null)]
        };
        var request = new ChartLayoutRequest
        {
            Chart = chart, Categories = ["A"], Series = [],
            PlotArea = new PlotRect(0, 0, 200, 100), TextMeasurer = new AvaloniaTextMeasurer()
        };
        var projected = LiveChartAxisNumberFormatResolver.Apply(workbook, request).Chart;
        Assert.Equal("0.0", projected.YAxisNumberFormatCode);
        Assert.Equal("0%", projected.SecondaryAxisNumberFormatCode);
        Assert.Null(chart.SecondaryAxisNumberFormatCode);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void LinkedValueAxesUseTheFirstSeriesActuallyAssignedToEachAxis(bool implicitAssignment, bool referenced)
    {
        var workbook = new Workbook("Axis assignments");
        var sheet = workbook.AddSheet("Data");
        for (uint col = 2; col <= 4; col++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, 2, col), new NumberValue(1));
            sheet.GetCell(2, col)!.StyleId = workbook.RegisterStyle(new CellStyle
            {
                NumberFormat = col == 2 ? "0.00" : col == 3 ? "0%" : "0.000"
            });
        }
        var chart = new ChartModel
        {
            Type = ChartType.Column, DataRange = GridRange.Parse("A1:D3", sheet.Id),
            FirstRowIsHeader = true, FirstColIsCategories = true,
            ShowSecondaryAxis = true, SecondaryAxisSeriesIndexes = implicitAssignment ? [] : [0],
            YAxisNumberFormatSourceLinked = true, SecondaryAxisNumberFormatSourceLinked = true,
            VerbatimSeriesFormulas = referenced
                ? [new(0, "Data!$B$2:$B$3", null, null), new(1, "Data!$C$2:$C$3", null, null),
                   new(2, "Data!$D$2:$D$3", null, null)] : null
        };
        var request = new ChartLayoutRequest
        {
            Chart = chart, Categories = [], Series = [],
            PlotArea = new PlotRect(0, 0, 200, 100), TextMeasurer = new AvaloniaTextMeasurer()
        };
        var projected = LiveChartAxisNumberFormatResolver.Apply(workbook, request).Chart;
        Assert.Equal(implicitAssignment ? "0.00" : "0%", projected.YAxisNumberFormatCode);
        Assert.Equal(implicitAssignment ? "0%" : "0.00", projected.SecondaryAxisNumberFormatCode);
        Assert.Null(chart.YAxisNumberFormatCode);
    }
}
