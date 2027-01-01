using FluentAssertions;
using FreeX.App.Presentation.PageLayout;
using FreeX.App.Presentation.Sparklines;
using FreeX.App.Presentation.ConditionalFormatting;
using FreeX.App.Presentation.Tests.Charts;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.PageLayout;

public sealed class PrintPreviewPaginationContextTests
{
    private static readonly FakeTextMeasurer Measurer = new();

    private static (Workbook Workbook, Sheet Sheet) CreateBook()
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        return (workbook, sheet);
    }

    [Fact]
    public void TryCreate_EmptySheetUsesPaperOrientationAndFooter()
    {
        var (workbook, sheet) = CreateBook();
        sheet.PageOrientation = WorksheetPageOrientation.Landscape;
        sheet.PageFooter = new WorksheetHeaderFooter("", "Page &P of &N", "");

        PrintPreviewPaginationContext.TryCreate(workbook, sheet, Measurer, out var context).Should().BeTrue();

        context.PageCount.Should().Be(1);
        var layout = context.BuildPage(0)!;
        layout.Cells.Should().NotContain(cell => cell.Text.Length > 0);
        layout.FooterRuns.Select(run => run.Text).Should().ContainSingle("Page 1 of 1");
        var painting = context.BuildPainting(0)!;
        painting.PageBounds.Width.Should().BeGreaterThan(painting.PageBounds.Height);
    }

    [Theory]
    [InlineData(SparklineKind.Column, false)]
    [InlineData(SparklineKind.Column, true)]
    [InlineData(SparklineKind.WinLoss, false)]
    [InlineData(SparklineKind.WinLoss, true)]
    public void ColumnSparklinePreviewHonorsDateSpacingAndDirection(SparklineKind kind, bool rightToLeft)
    {
        var (workbook, sheet) = CreateBook();
        sheet.PrintArea = GridRange.Parse("A1:D2", sheet.Id);
        double[] values = [2, 4, 3];
        double[] dates = [1, 2, 10];
        for (var index = 0; index < values.Length; index++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, 1, (uint)index + 1), new NumberValue(values[index]));
            sheet.SetCell(new CellAddress(sheet.Id, 2, (uint)index + 1), new NumberValue(dates[index]));
        }
        var color = new CellColor(12, 34, 56);
        var sparkline = new SparklineModel
        {
            Kind = kind, DataRange = GridRange.Parse("A1:C1", sheet.Id),
            DateAxisRange = GridRange.Parse("A2:C2", sheet.Id), Location = CellAddress.Parse("D1", sheet.Id),
            RightToLeft = rightToLeft, SeriesColor = color
        };
        sheet.Sparklines.Add(sparkline);

        PrintPreviewPaginationContext.TryCreate(workbook, sheet, Measurer, out var context).Should().BeTrue();
        var block = context.BuildPage(0)!.Sparklines.Single();
        var expected = SparklineLayoutEngine.CalculateColumnLayout(sparkline, values, block.Bounds,
            block.AxisScale.MaximumAbsolute, dates).Bars.Select(bar => bar.Rect).ToArray();
        var actual = context.BuildPainting(0)!.Instructions
            .Where(item => item.Kind == PrintPreviewPaintKind.Rectangle && item.Fill == PresentationRgb.FromCellColor(color))
            .Select(item => new LayoutRect(item.Left, item.Top, item.Width, item.Height)).ToArray();
        actual.Should().Equal(expected);
    }

    [Fact]
    public void LineSparklinePreviewPaintsNearEqualHighAndLowMarkers()
    {
        var (workbook, sheet) = CreateBook();
        sheet.PrintArea = GridRange.Parse("A1:E2", sheet.Id);
        var values = new[] { -2d, -2d + 1e-11, 3d, 3d - 1e-11 };
        for (var index = 0; index < values.Length; index++)
            sheet.SetCell(new CellAddress(sheet.Id, 1, (uint)index + 1), new NumberValue(values[index]));
        var high = new CellColor(1, 2, 3);
        var low = new CellColor(4, 5, 6);
        sheet.Sparklines.Add(new SparklineModel
        {
            DataRange = GridRange.Parse("A1:D1", sheet.Id),
            Location = CellAddress.Parse("E1", sheet.Id),
            ShowHighPoint = true,
            ShowLowPoint = true,
            HighPointColor = high,
            LowPointColor = low,
        });

        PrintPreviewPaginationContext.TryCreate(workbook, sheet, Measurer, out var context).Should().BeTrue();
        var instructions = context.BuildPainting(0)!.Instructions;
        instructions.Count(i => i.Kind == PrintPreviewPaintKind.Ellipse && i.Fill == PresentationRgb.FromCellColor(high)).Should().Be(2);
        instructions.Count(i => i.Kind == PrintPreviewPaintKind.Ellipse && i.Fill == PresentationRgb.FromCellColor(low)).Should().Be(2);
    }

    [Theory]
    [InlineData(-5, 10, -10, 20)]
    public void ColumnSparklinePreviewUsesIndependentAxisBounds(double negative, double positive, double minimum, double maximum)
    {
        var (workbook, sheet) = CreateBook();
        sheet.PrintArea = GridRange.Parse("A1:C1", sheet.Id);
        sheet.SetCell(CellAddress.Parse("A1", sheet.Id), new NumberValue(negative));
        sheet.SetCell(CellAddress.Parse("B1", sheet.Id), new NumberValue(positive));
        var series = new CellColor(12, 34, 56);
        var axis = new CellColor(65, 43, 21);
        sheet.Sparklines.Add(new SparklineModel
        {
            Kind = SparklineKind.Column, DataRange = GridRange.Parse("A1:B1", sheet.Id),
            Location = CellAddress.Parse("C1", sheet.Id), SeriesColor = series, AxisColor = axis, ShowAxis = true,
            MinAxisType = SparklineAxisScaling.Custom, ManualMin = minimum,
            MaxAxisType = SparklineAxisScaling.Custom, ManualMax = maximum
        });
        PrintPreviewPaginationContext.TryCreate(workbook, sheet, Measurer, out var context).Should().BeTrue();
        var instructions = context.BuildPainting(0)!.Instructions;
        var bars = instructions.Where(item => item.Kind == PrintPreviewPaintKind.Rectangle &&
            item.Fill == PresentationRgb.FromCellColor(series)).ToArray();
        bars.Should().HaveCount(2);
        var heights = bars.Select(bar => bar.Y2).ToArray();
        (heights[1] / heights[0]).Should().BeApproximately(2, 0.001);
        var axisLine = instructions.Single(item => item.Kind == PrintPreviewPaintKind.Line &&
            item.Stroke == PresentationRgb.FromCellColor(axis));
        bars[0].Y1.Should().BeApproximately(axisLine.Y1, 0.001);
        (bars[1].Y1 + bars[1].Y2).Should().BeApproximately(axisLine.Y1, 0.001);
    }

    [Theory]
    [InlineData(SparklineKind.Line, false)]
    [InlineData(SparklineKind.Line, true)]
    [InlineData(SparklineKind.Column, false)]
    [InlineData(SparklineKind.Column, true)]
    public void SparklinePreviewHonorsBlackAndWhite(SparklineKind kind, bool blackAndWhite)
    {
        var (workbook, sheet) = CreateBook();
        sheet.PrintArea = GridRange.Parse("A1:D2", sheet.Id);
        sheet.PrintBlackAndWhite = blackAndWhite;
        for (uint col = 1; col <= 3; col++)
            sheet.SetCell(new CellAddress(sheet.Id, 1, col), new NumberValue(col));

        var color = new CellColor(12, 34, 56);
        sheet.Sparklines.Add(new SparklineModel
        {
            Kind = kind, DataRange = GridRange.Parse("A1:C1", sheet.Id),
            Location = CellAddress.Parse("D1", sheet.Id), SeriesColor = color,
            ShowMarkers = true, MarkersColor = color
        });

        PrintPreviewPaginationContext.TryCreate(workbook, sheet, Measurer, out var context).Should().BeTrue();
        var expected = blackAndWhite ? new PresentationRgb(0, 0, 0) : PresentationRgb.FromCellColor(color);
        var marks = context.BuildPainting(0)!.Instructions.Where(item =>
            kind == SparklineKind.Line ? item.Kind == PrintPreviewPaintKind.Ellipse : item.Kind == PrintPreviewPaintKind.Rectangle);
        marks.Count(item => item.Fill == expected).Should().BeGreaterThanOrEqualTo(3);
        if (blackAndWhite)
            marks.Should().NotContain(item => item.Fill == PresentationRgb.FromCellColor(color));
    }

    [Fact]
    public void TryCreate_SingleCellSheetHasOnePage()
    {
        var (workbook, sheet) = CreateBook();
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("hello"));

        PrintPreviewPaginationContext.TryCreate(workbook, sheet, Measurer, out var context).Should().BeTrue();
        context.PageCount.Should().Be(1);
    }

    [Fact]
    public void TryCreate_WideTallRangeProducesMultiplePages()
    {
        var (workbook, sheet) = CreateBook();
        for (uint r = 1; r <= 200; r += 50)
            sheet.SetCell(new CellAddress(sheet.Id, r, 1), new NumberValue(r));
        sheet.PrintArea = new GridRange(
            new CellAddress(sheet.Id, 1, 1),
            new CellAddress(sheet.Id, 400, 60));

        PrintPreviewPaginationContext.TryCreate(workbook, sheet, Measurer, out var context).Should().BeTrue();
        context.PageCount.Should().BeGreaterThan(1);
    }

    [Fact]
    public void ActiveSheetCommentAppendixCountsTowardFooterTotalAndUsesPrintedCells()
    {
        var (workbook, sheet) = CreateBook();
        var printedCell = new CellAddress(sheet.Id, 1, 1);
        var excludedCell = new CellAddress(sheet.Id, 10, 2);
        sheet.SetCell(printedCell, new TextValue("Printed value"));
        sheet.PrintArea = new GridRange(printedCell, printedCell);
        sheet.FirstPageNumber = 4;
        sheet.PageFooter = new WorksheetHeaderFooter("", "Page &P of &N", "");
        sheet.PrintComments = WorksheetPrintComments.AtEnd;
        sheet.Comments[printedCell] = "Printed note";
        sheet.Comments[excludedCell] = "Excluded note";

        PrintPreviewPaginationContext.TryCreate(workbook, sheet, Measurer, out var context).Should().BeTrue();

        context.PageCount.Should().Be(2);
        context.BuildPage(0)!.FooterRuns.Select(run => run.Text).Should().ContainSingle("Page 4 of 2");
        var appendix = context.BuildPainting(1)!;
        appendix.PageNumber.Should().Be(5);
        appendix.Instructions.Select(instruction => instruction.Text)
            .Should().Contain("Comments")
            .And.Contain("A1: Printed note")
            .And.NotContain("B10: Excluded note");
        context.BuildPainting(2).Should().BeNull();
    }

    [Fact]
    public void BuildPage_OutOfRangeIndexReturnsNull()
    {
        var (workbook, sheet) = CreateBook();
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(1));
        PrintPreviewPaginationContext.TryCreate(workbook, sheet, Measurer, out var context).Should().BeTrue();

        context.BuildPage(context.PageCount).Should().BeNull();
        context.BuildPage(-1).Should().BeNull();
    }

    [Fact]
    public void BuildPage_ProducesLayoutThatFlattensToInstructions()
    {
        var (workbook, sheet) = CreateBook();
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Name"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Value"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("Apples"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(42));
        sheet.PrintGridlines = true;
        sheet.PrintHeadings = true;

        PrintPreviewPaginationContext.TryCreate(workbook, sheet, Measurer, out var context).Should().BeTrue();

        var layout = context.BuildPage(0);

        layout.Should().NotBeNull();
        var painting = PrintPreviewInstructionBuilder.Build(layout!);

        painting.Instructions.Should().NotBeEmpty();
        painting.Instructions[0].Kind.Should().Be(PrintPreviewPaintKind.Rectangle);
        painting.Instructions.Should().Contain(i => i.Kind == PrintPreviewPaintKind.Line);
        painting.Instructions.Should().Contain(i =>
            i.Kind == PrintPreviewPaintKind.Text && i.Text == "Apples");
        painting.PageNumber.Should().Be(1);
    }
}
