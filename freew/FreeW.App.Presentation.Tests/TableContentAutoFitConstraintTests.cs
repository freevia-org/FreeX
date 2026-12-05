using FreeW.App.Presentation.DocumentView;

namespace FreeW.App.Presentation.Tests;

public sealed class TableContentAutoFitConstraintTests
{
    [Fact]
    public void ExpandsBeyondPreferredWidthWhenNonbreakingMinimaFitThePage()
    {
        var table = CreateTable(preferredWidthPt: 150, [75, 75], [null, null]);
        var source = SourceSnapshot.Capture(table);
        // These supplied widths describe single nonbreaking tokens, so their minimum and maximum
        // content widths coincide. Zero insets isolate allocation from renderer-specific reservations.
        var measurements = new TableCellIntrinsicWidth[] { new(0, 0, 200, 200), new(0, 1, 50, 50) };

        var widths = TableColumnLayoutPlanner.BuildIntrinsicAutoFitWidths(
            table, availableWidthDip: 400, measurements)?.ColumnWidthsDip;

        source.AssertUnchanged(table);
        widths.Should().NotBeNull();
        widths!.Count.Should().Be(2);
        widths[0].Should().BeGreaterThanOrEqualTo(200);
        widths[1].Should().BeGreaterThanOrEqualTo(50);
        widths.Sum().Should().BeGreaterThan(200, "the preferred table width is softer than feasible content minima");
        widths.Sum().Should().BeLessThanOrEqualTo(400);
    }

    [Theory]
    [InlineData(50d, 150d)]
    [InlineData(150d, 50d)]
    public void PreservesConsistentCellPreferencesWhenContentsAndPageDoNotConflict(
        double firstWidthPt, double secondWidthPt)
    {
        var table = CreateTable(
            preferredWidthPt: 200,
            [firstWidthPt, secondWidthPt],
            [firstWidthPt, secondWidthPt]);
        var source = SourceSnapshot.Capture(table);
        var measurements = new TableCellIntrinsicWidth[] { new(0, 0, 20, 20), new(0, 1, 20, 20) };

        var widths = TableColumnLayoutPlanner.BuildIntrinsicAutoFitWidths(
            table, availableWidthDip: 400, measurements)?.ColumnWidthsDip;

        source.AssertUnchanged(table);
        widths.Should().NotBeNull();
        widths!.Count.Should().Be(2);
        // The grid, both explicit tcW preferences and tblW agree, and each token fits its cell.
        // No conflicting content or page constraint requires overriding any preference.
        widths[0].Should().BeApproximately(PageLayout.PointsToDip(firstWidthPt), 0.001);
        widths[1].Should().BeApproximately(PageLayout.PointsToDip(secondWidthPt), 0.001);
        widths.Should().OnlyContain(width => width >= 20);
        widths.Sum().Should().BeApproximately(PageLayout.PointsToDip(200), 0.001);
        widths.Sum().Should().BeLessThanOrEqualTo(400);
    }

    private static Table CreateTable(double preferredWidthPt, double[] gridWidthsPt, double?[] cellWidthsPt)
    {
        var table = Table.Create(1, 2);
        table.AutoFit = AutoFitMode.Contents;
        table.PreferredWidthPt = preferredWidthPt;
        table.ColumnWidthsPt.AddRange(gridWidthsPt);
        for (var index = 0; index < 2; index++)
        {
            var cell = table.Rows[0].Cells[index];
            cell.WidthPt = cellWidthsPt[index];
            var paragraph = cell.Paragraphs.Single();
            paragraph.StyleId = "AutoFitConstraintParagraph";
            paragraph.Runs.Add(new Run(index == 0 ? "NonbreakingLeft" : "NonbreakingRight"));
        }
        return table;
    }

    private sealed record SourceSnapshot(
        AutoFitMode AutoFit,
        double? PreferredWidthPt,
        double? PreferredWidthPercent,
        double[] GridWidthsPt,
        TableRow Row,
        CellSnapshot[] Cells)
    {
        public static SourceSnapshot Capture(Table table) => new(
            table.AutoFit,
            table.PreferredWidthPt,
            table.PreferredWidthPercent,
            table.ColumnWidthsPt.ToArray(),
            table.Rows.Single(),
            table.Rows.Single().Cells.Select(cell => new CellSnapshot(
                cell, cell.WidthPt, cell.GridSpan, cell.TextDirection,
                cell.Paragraphs.Single(), cell.Paragraphs.Single().Formatting,
                cell.Paragraphs.Single().StyleId,
                cell.Paragraphs.Single().Runs.Single(),
                cell.Paragraphs.Single().Runs.Single().Formatting,
                cell.Paragraphs.Single().Runs.Single().Text)).ToArray());

        public void AssertUnchanged(Table table)
        {
            table.AutoFit.Should().Be(AutoFit);
            table.PreferredWidthPt.Should().Be(PreferredWidthPt);
            table.PreferredWidthPercent.Should().Be(PreferredWidthPercent);
            table.ColumnWidthsPt.Should().Equal(GridWidthsPt);
            table.Rows.Should().ContainSingle().Which.Should().BeSameAs(Row);
            Row.Cells.Count.Should().Be(Cells.Length);
            for (var index = 0; index < Cells.Length; index++)
            {
                var before = Cells[index];
                var cell = Row.Cells[index];
                cell.Should().BeSameAs(before.Cell);
                cell.WidthPt.Should().Be(before.WidthPt);
                cell.GridSpan.Should().Be(before.GridSpan);
                cell.TextDirection.Should().Be(before.TextDirection);
                cell.NestedTables.Should().BeEmpty();
                cell.NestedTableParagraphOffsets.Should().BeEmpty();
                cell.Paragraphs.Should().ContainSingle().Which.Should().BeSameAs(before.Paragraph);
                before.Paragraph.Formatting.Should().Be(before.ParagraphFormatting);
                before.Paragraph.StyleId.Should().Be(before.StyleId);
                before.Paragraph.Runs.Should().ContainSingle().Which.Should().BeSameAs(before.Run);
                before.Run.Formatting.Should().Be(before.RunFormatting);
                before.Run.Text.Should().Be(before.Text);
            }
        }
    }

    private sealed record CellSnapshot(
        TableCell Cell,
        double? WidthPt,
        int GridSpan,
        CellTextDirection TextDirection,
        Paragraph Paragraph,
        ParagraphFormatting ParagraphFormatting,
        string? StyleId,
        Run Run,
        RunFormatting RunFormatting,
        string Text);
}
