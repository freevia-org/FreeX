using FreeX.App.Presentation.Charts;
using FreeX.App.Presentation.Sparklines;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.Sparklines;

public sealed class SparklineSeriesReaderSpanInterpolationTests
{
    [Fact]
    public void SpanConnectsRealPointsAcrossBlanksUsingDatePositions()
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(0));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 4), new NumberValue(10));
        var sparkline = new SparklineModel
        {
            DataRange = GridRange.Parse("A1:D1", sheet.Id),
            Location = new CellAddress(sheet.Id, 2, 1),
            Kind = SparklineKind.Line,
            DisplayEmptyCellsAs = SparklineEmptyCellDisplay.Span,
            ShowMarkers = true
        };
        var values = SparklineSeriesReader.ReadSeries(workbook, sheet, sparkline);
        Assert.Equal(4, values.Count);
        Assert.True(double.IsNaN(values[1]) && double.IsNaN(values[2]));
        var rect = new LayoutRect(0, 0, 100, 40);
        var dates = new double[] { 0, 1, 9, 10 };
        var layout = SparklineLayoutEngine.CalculateLineLayout(sparkline, values, rect, datePositions: dates);
        var segment = Assert.Single(layout.Segments);
        Assert.Equal(0, segment.Start.X);
        Assert.Equal(100, segment.End.X);
        Assert.Equal(40, segment.Start.Y);
        Assert.Equal(0, segment.End.Y);
        var points = SparklineLayoutEngine.GetLinePoints(sparkline, values, rect, null, null, dates);
        Assert.Equal(new[] { 0, 3 }, points.Select(point => point.Index));
        Assert.Null(SparklineLineMarkerColorPlanner.Resolve(sparkline, values)[1]);
        sparkline.DisplayEmptyCellsAs = SparklineEmptyCellDisplay.Gap;
        Assert.Empty(SparklineLayoutEngine.CalculateLineLayout(sparkline, values, rect, datePositions: dates).Segments);
        sparkline.DisplayEmptyCellsAs = SparklineEmptyCellDisplay.Zero;
        var zeros = SparklineSeriesReader.ReadSeries(workbook, sheet, sparkline);
        Assert.Equal(new double[] { 0, 0, 0, 10 }, zeros);
    }

    [Fact]
    public void SpanLeavesLeadingAndTrailingBlanksWithoutMarkers()
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new NumberValue(2));
        var sparkline = new SparklineModel
        {
            DataRange = GridRange.Parse("A1:C1", sheet.Id),
            DisplayEmptyCellsAs = SparklineEmptyCellDisplay.Span
        };
        var values = SparklineSeriesReader.ReadSeries(workbook, sheet, sparkline);
        Assert.True(double.IsNaN(values[0]) && double.IsNaN(values[2]));
        var layout = SparklineLayoutEngine.CalculateLineLayout(sparkline, values, new LayoutRect(0, 0, 100, 40));
        Assert.NotNull(layout.SinglePoint);
        Assert.Empty(layout.Segments);
    }
}
