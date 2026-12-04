using FreeX.Core.Commands;
using FreeX.Core.Model;
using FluentAssertions;

namespace FreeX.Core.Model.Tests;

public class SheetLayoutCommandTests
{
    private static (Workbook wb, Sheet sheet, ICommandContext ctx) Setup()
    {
        var wb = new Workbook("test");
        var sheet = wb.AddSheet("Sheet1");
        return (wb, sheet, new TestCommandContext(wb));
    }

    [Fact]
    public void AutoFitSizingService_ColumnWidthGrowsForLongDisplayText()
    {
        var width = AutoFitSizingService.EstimateColumnWidth(["short", "a much longer display value"], defaultWidth: 8.43);

        width.Should().BeGreaterThan(8.43);
    }

    [Fact]
    public void AutoFitSizingService_ColumnWidthShrinksShortTextBelowDefaultWidthLikeExcel()
    {
        // Real Excel autofits a column holding one narrow glyph far below the default width.
        var width = AutoFitSizingService.EstimateColumnWidth(["x"], defaultWidth: 8.43);

        width.Should().BeApproximately(1.1, 0.3);
        width.Should().BeLessThan(8.43);
    }

    [Fact]
    public void AutoFitSizingService_ColumnWidthKeepsEmptyInputAtLeastDefaultWidth()
    {
        AutoFitSizingService.EstimateColumnWidth(Array.Empty<string>(), defaultWidth: 8.43)
            .Should().BeApproximately(8.43, 0.01);

        AutoFitSizingService.EstimateColumnWidth([""], defaultWidth: 8.43)
            .Should().BeApproximately(8.43, 0.01);
    }

    [Fact]
    public void AutoFitSizingService_RowHeightGrowsForMultilineDisplayText()
    {
        var height = AutoFitSizingService.EstimateRowHeight(
            [new AutoFitCellText("first line\nsecond line\nthird line", WrapText: true, ColumnWidth: 30)],
            defaultHeight: 20);

        height.Should().BeGreaterThan(20);

        // Without Wrap Text Excel keeps a multi-line cell at one line.
        AutoFitSizingService.EstimateRowHeight(["first line\nsecond line\nthird line"], defaultHeight: 20)
            .Should().Be(20);
    }

    [Fact]
    public void AutoFitSizingService_RowHeightKeepsLongUnwrappedTextAtDefaultHeight()
    {
        var height = AutoFitSizingService.EstimateRowHeight(["a much longer display value that should widen its column instead"], defaultHeight: 20);

        height.Should().BeApproximately(20, 0.01);
    }

    [Fact]
    public void AutoFitSizingService_ClampsColumnWidthToBounds()
    {
        AutoFitSizingService.EstimateColumnWidth([""], defaultWidth: 8)
            .Should().Be(8);

        AutoFitSizingService.EstimateColumnWidth([new string('x', 1_000)], defaultWidth: 8)
            .Should().Be(255);
    }

    [Fact]
    public void AutoFitSizingService_ClampsRowHeightToBounds()
    {
        AutoFitSizingService.EstimateRowHeight([""], defaultHeight: 8)
            .Should().Be(16);

        // R83-commands-rowcol-size-5-3: the max-height clamp is Excel's real 409.5pt row-height
        // ceiling converted to the pixel unit RowHeights stores (409.5 * 96/72 = 546), not the old,
        // far-too-low 220 (~165pt) cap.
        AutoFitSizingService.EstimateRowHeight(
                [new AutoFitCellText(string.Join('\n', Enumerable.Repeat("line", 50)), WrapText: true, ColumnWidth: 30)],
                defaultHeight: 20)
            .Should().Be(AutoFitSizingService.MaximumRowHeight);
        AutoFitSizingService.MaximumRowHeight.Should().BeApproximately(546.0, 0.01);
    }

    [Fact]
    public void AutoFitEstimatedRowHeightCommand_UndoRestoresPreviousOverrides()
    {
        var (_, sheet, ctx) = Setup();
        sheet.RowHeights[1] = 19;

        var height = AutoFitSizingService.EstimateRowHeight(["first\nsecond"], sheet.DefaultRowHeight);
        var cmd = new SetRowHeightCommand(sheet.Id, 1, 1, height);

        cmd.Apply(ctx).Success.Should().BeTrue();
        sheet.RowHeights[1].Should().Be(height);

        cmd.Revert(ctx);

        sheet.RowHeights[1].Should().Be(19);
    }

    [Fact]
    public void AutoFitEstimatedColumnWidthCommand_UndoRestoresPreviousOverrides()
    {
        var (_, sheet, ctx) = Setup();
        sheet.ColumnWidths[1] = 12;

        var width = AutoFitSizingService.EstimateColumnWidth(["a much longer display value"], sheet.DefaultColumnWidth);
        var cmd = new SetColumnWidthCommand(sheet.Id, 1, 1, width);

        cmd.Apply(ctx).Success.Should().BeTrue();
        sheet.ColumnWidths[1].Should().Be(width);

        cmd.Revert(ctx);

        sheet.ColumnWidths[1].Should().Be(12);
    }

    [Fact]
    public void SetRowHeightCommand_SetsHeightForRowsAndUndoRestoresPreviousOverrides()
    {
        var (_, sheet, ctx) = Setup();
        sheet.RowHeights[2] = 18;
        sheet.RowHeights[4] = 24;

        var cmd = new SetRowHeightCommand(sheet.Id, 2, 4, 30);
        var outcome = cmd.Apply(ctx);

        outcome.Success.Should().BeTrue();
        sheet.RowHeights[2].Should().Be(30);
        sheet.RowHeights[3].Should().Be(30);
        sheet.RowHeights[4].Should().Be(30);

        cmd.Revert(ctx);

        sheet.RowHeights[2].Should().Be(18);
        sheet.RowHeights.Should().NotContainKey(3);
        sheet.RowHeights[4].Should().Be(24);
    }

    [Fact]
    public void SetRowHeightCommand_AcceptsExcelMaximumHeight()
    {
        var (_, sheet, ctx) = Setup();

        var outcome = new SetRowHeightCommand(sheet.Id, 1, 1, 409.5).Apply(ctx);

        outcome.Success.Should().BeTrue();
        sheet.RowHeights[1].Should().Be(409.5);
    }

    [Fact]
    public void R102_SetRowHeightCommand_AcceptsPixelHeightUpToExcelMaximum()
    {
        // R102: Sheet.RowHeights stores pixels at 96 DPI, and Excel's real "0 to 409.5 points"
        // row-height ceiling is 546 pixels (409.5 * 96/72) in that unit -- the same conversion
        // RowColumnSizingPlanner.CreateRowHeightCommand applies to a dialog-entered point value
        // before constructing this command, and the same cap AutoFitSizingService.MaximumRowHeight
        // already enforces. A pixel height between the old (wrong) 409.5 ceiling and the true
        // 546px ceiling -- e.g. a row that needs Excel's real ~320pt of wrapped content, which is
        // 320 * 96/72 = ~427px -- must be accepted, not rejected.
        var (_, sheet, ctx) = Setup();
        var pixelHeight = 320.0 * (96.0 / 72.0);
        pixelHeight.Should().BeInRange(409.5, AutoFitSizingService.MaximumRowHeight);

        var outcome = new SetRowHeightCommand(sheet.Id, 1, 1, pixelHeight).Apply(ctx);

        outcome.Success.Should().BeTrue();
        sheet.RowHeights[1].Should().Be(pixelHeight);
    }

    [Fact]
    public void R102_SetRowHeightCommand_AcceptsAutoFitEstimateAboveOldPointsCeiling()
    {
        // R102 (real entry point): AutoFitSizingService.EstimateRowHeight is the actual producer
        // fed into SetRowHeightCommand by AutoFit Row Height (RowColumnSizingPlanner
        // .CreateAutoFitRowHeightCommand). Heavily wrapped content can legitimately estimate a
        // pixel height above the old (wrong) 409.5-points-as-pixels ceiling but at or below the
        // true 546px maximum; the command must still apply it instead of no-op'ing.
        var (_, sheet, ctx) = Setup();
        var texts = new[] { new AutoFitCellText(string.Join('\n', Enumerable.Repeat("line", 50)), WrapText: true, ColumnWidth: 30) };
        var estimatedHeight = AutoFitSizingService.EstimateRowHeight(texts, defaultHeight: 20);
        estimatedHeight.Should().Be(AutoFitSizingService.MaximumRowHeight);
        estimatedHeight.Should().BeGreaterThan(409.5);

        var cmd = new SetRowHeightCommand(sheet.Id, 1, 1, estimatedHeight);
        var outcome = cmd.Apply(ctx);

        outcome.Success.Should().BeTrue();
        sheet.RowHeights[1].Should().Be(estimatedHeight);
    }

    [Fact]
    public void SetRowHeightCommand_WithNullHeightClearsOverridesAndUndoRestores()
    {
        var (_, sheet, ctx) = Setup();
        sheet.RowHeights[1] = 19;
        sheet.RowHeights[2] = 21;

        var cmd = new SetRowHeightCommand(sheet.Id, 1, 2, height: null);
        var outcome = cmd.Apply(ctx);

        outcome.Success.Should().BeTrue();
        sheet.RowHeights.Should().NotContainKey(1);
        sheet.RowHeights.Should().NotContainKey(2);

        cmd.Revert(ctx);

        sheet.RowHeights[1].Should().Be(19);
        sheet.RowHeights[2].Should().Be(21);
    }

    [Fact]
    public void SetRowHeightCommand_WithZeroHeightHidesRowsAndUndoRestores()
    {
        var (_, sheet, ctx) = Setup();
        sheet.RowHeights[1] = 19;
        sheet.HiddenRows.Add(2);

        var cmd = new SetRowHeightCommand(sheet.Id, 1, 2, height: 0);
        var outcome = cmd.Apply(ctx);

        outcome.Success.Should().BeTrue();
        sheet.RowHeights.Should().NotContainKey(1);
        sheet.RowHeights.Should().NotContainKey(2);
        sheet.HiddenRows.Should().BeEquivalentTo([1u, 2u]);

        cmd.Revert(ctx);

        sheet.RowHeights[1].Should().Be(19);
        sheet.RowHeights.Should().NotContainKey(2);
        sheet.HiddenRows.Should().BeEquivalentTo([2u]);
    }

    [Fact]
    public void SetRowHeightCommand_WithPositiveHeightUnhidesRows()
    {
        var (_, sheet, ctx) = Setup();
        sheet.HiddenRows.Add(1);

        var outcome = new SetRowHeightCommand(sheet.Id, 1, 1, height: 25).Apply(ctx);

        outcome.Success.Should().BeTrue();
        sheet.RowHeights[1].Should().Be(25);
        sheet.HiddenRows.Should().NotContain(1);
    }

    [Fact]
    public void SetColumnWidthCommand_SetsWidthForColumnsAndUndoRestoresPreviousOverrides()
    {
        var (_, sheet, ctx) = Setup();
        sheet.ColumnWidths[1] = 10;
        sheet.ColumnWidths[3] = 16;

        var cmd = new SetColumnWidthCommand(sheet.Id, 1, 3, 22);
        var outcome = cmd.Apply(ctx);

        outcome.Success.Should().BeTrue();
        sheet.ColumnWidths[1].Should().Be(22);
        sheet.ColumnWidths[2].Should().Be(22);
        sheet.ColumnWidths[3].Should().Be(22);

        cmd.Revert(ctx);

        sheet.ColumnWidths[1].Should().Be(10);
        sheet.ColumnWidths.Should().NotContainKey(2);
        sheet.ColumnWidths[3].Should().Be(16);
    }

    [Fact]
    public void SetColumnWidthCommand_WithZeroWidthHidesColumnsAndUndoRestores()
    {
        var (_, sheet, ctx) = Setup();
        sheet.ColumnWidths[1] = 10;
        sheet.HiddenCols.Add(2);

        var cmd = new SetColumnWidthCommand(sheet.Id, 1, 2, width: 0);
        var outcome = cmd.Apply(ctx);

        outcome.Success.Should().BeTrue();
        sheet.ColumnWidths.Should().NotContainKey(1);
        sheet.ColumnWidths.Should().NotContainKey(2);
        sheet.HiddenCols.Should().BeEquivalentTo([1u, 2u]);

        cmd.Revert(ctx);

        sheet.ColumnWidths[1].Should().Be(10);
        sheet.ColumnWidths.Should().NotContainKey(2);
        sheet.HiddenCols.Should().BeEquivalentTo([2u]);
    }

    [Fact]
    public void SetColumnWidthCommand_WithPositiveWidthUnhidesColumns()
    {
        var (_, sheet, ctx) = Setup();
        sheet.HiddenCols.Add(1);

        var outcome = new SetColumnWidthCommand(sheet.Id, 1, 1, width: 12).Apply(ctx);

        outcome.Success.Should().BeTrue();
        sheet.ColumnWidths[1].Should().Be(12);
        sheet.HiddenCols.Should().NotContain(1);
    }

    [Fact]
    public void SetColumnWidthCommand_RejectsNegativeWidth()
    {
        var (_, sheet, ctx) = Setup();

        var outcome = new SetColumnWidthCommand(sheet.Id, 1, 1, -1).Apply(ctx);

        outcome.Success.Should().BeFalse();
        outcome.ErrorMessage.Should().Contain("0 to 255");
        sheet.ColumnWidths.Should().BeEmpty();
    }

    [Fact]
    public void SetRowHeightCommand_RejectsHeightAboveExcelMaximum()
    {
        // R102: SetRowHeightCommand's height parameter is in the same pixel unit as
        // Sheet.RowHeights (see AutoFitSizingService.MaximumRowHeight), so the ceiling this
        // guard enforces is that pixel-space cap (546 = 409.5pt * 96/72), not the raw points
        // number -- see SetRowHeightCommand_AcceptsPixelHeightUpToExcelMaximum for a legal
        // pixel height just under that cap that must succeed.
        var (_, sheet, ctx) = Setup();

        var outcome = new SetRowHeightCommand(sheet.Id, 1, 1, AutoFitSizingService.MaximumRowHeight + 0.1).Apply(ctx);

        outcome.Success.Should().BeFalse();
        outcome.ErrorMessage.Should().Contain("546");
        sheet.RowHeights.Should().BeEmpty();
    }

    [Fact]
    public void SetColumnWidthCommand_RejectsWidthAboveExcelMaximum()
    {
        var (_, sheet, ctx) = Setup();

        var outcome = new SetColumnWidthCommand(sheet.Id, 1, 1, 255.1).Apply(ctx);

        outcome.Success.Should().BeFalse();
        outcome.ErrorMessage.Should().Contain("0 to 255");
        sheet.ColumnWidths.Should().BeEmpty();
    }

    [Fact]
    public void SetRowHeightCommand_RejectsNonFiniteHeight()
    {
        var (_, sheet, ctx) = Setup();

        new SetRowHeightCommand(sheet.Id, 1, 1, double.NaN)
            .Apply(ctx).Success.Should().BeFalse();
        new SetRowHeightCommand(sheet.Id, 1, 1, double.PositiveInfinity)
            .Apply(ctx).Success.Should().BeFalse();

        sheet.RowHeights.Should().BeEmpty();
    }

    [Fact]
    public void SetColumnWidthCommand_RejectsNonFiniteWidth()
    {
        var (_, sheet, ctx) = Setup();

        new SetColumnWidthCommand(sheet.Id, 1, 1, double.NaN)
            .Apply(ctx).Success.Should().BeFalse();
        new SetColumnWidthCommand(sheet.Id, 1, 1, double.NegativeInfinity)
            .Apply(ctx).Success.Should().BeFalse();

        sheet.ColumnWidths.Should().BeEmpty();
    }

    [Fact]
    public void SetRowsHiddenCommand_HidesAndUnhidesRowsAndUndoRestores()
    {
        var (_, sheet, ctx) = Setup();
        sheet.HiddenRows.Add(1);
        sheet.HiddenRows.Add(3);

        var hide = new SetRowsHiddenCommand(sheet.Id, 2, 4, hidden: true);
        hide.Apply(ctx).Success.Should().BeTrue();

        sheet.HiddenRows.Should().BeEquivalentTo(new[] { 1u, 2u, 3u, 4u });

        hide.Revert(ctx);
        sheet.HiddenRows.Should().BeEquivalentTo(new[] { 1u, 3u });

        var unhide = new SetRowsHiddenCommand(sheet.Id, 1, 3, hidden: false);
        unhide.Apply(ctx).Success.Should().BeTrue();

        sheet.HiddenRows.Should().BeEmpty();

        unhide.Revert(ctx);
        sheet.HiddenRows.Should().BeEquivalentTo(new[] { 1u, 3u });
    }

    [Fact]
    public void SetColumnsHiddenCommand_HidesAndUnhidesColumnsAndUndoRestores()
    {
        var (_, sheet, ctx) = Setup();
        sheet.HiddenCols.Add(2);
        sheet.HiddenCols.Add(5);

        var hide = new SetColumnsHiddenCommand(sheet.Id, 3, 5, hidden: true);
        hide.Apply(ctx).Success.Should().BeTrue();

        sheet.HiddenCols.Should().BeEquivalentTo(new[] { 2u, 3u, 4u, 5u });

        hide.Revert(ctx);
        sheet.HiddenCols.Should().BeEquivalentTo(new[] { 2u, 5u });

        var unhide = new SetColumnsHiddenCommand(sheet.Id, 2, 5, hidden: false);
        unhide.Apply(ctx).Success.Should().BeTrue();

        sheet.HiddenCols.Should().BeEmpty();

        unhide.Revert(ctx);
        sheet.HiddenCols.Should().BeEquivalentTo(new[] { 2u, 5u });
    }

    [Fact]
    public void SetWorksheetViewModeCommand_SetsModeAndUndoRestores()
    {
        var (_, sheet, ctx) = Setup();
        sheet.ViewMode = WorksheetViewMode.PageBreakPreview;

        var command = new SetWorksheetViewModeCommand(sheet.Id, WorksheetViewMode.PageLayout);

        command.Apply(ctx).Success.Should().BeTrue();
        sheet.ViewMode.Should().Be(WorksheetViewMode.PageLayout);

        command.Revert(ctx);

        sheet.ViewMode.Should().Be(WorksheetViewMode.PageBreakPreview);
    }

    [Fact]
    public void SetWorksheetViewModeCommand_RejectsInvalidMode()
    {
        var (_, sheet, ctx) = Setup();

        var outcome = new SetWorksheetViewModeCommand(sheet.Id, (WorksheetViewMode)99).Apply(ctx);

        outcome.Success.Should().BeFalse();
        sheet.ViewMode.Should().Be(WorksheetViewMode.Normal);
    }

    [Fact]
    public void SetWorksheetViewOptionsCommand_SetsGridlinesAndHeadingsAndUndoRestores()
    {
        var (_, sheet, ctx) = Setup();
        sheet.ShowGridlines = true;
        sheet.ShowHeadings = false;
        sheet.ShowRulers = true;

        var command = new SetWorksheetViewOptionsCommand(sheet.Id, showGridlines: false, showHeadings: true, showRulers: false);

        command.Apply(ctx).Success.Should().BeTrue();
        sheet.ShowGridlines.Should().BeFalse();
        sheet.ShowHeadings.Should().BeTrue();
        sheet.ShowRulers.Should().BeFalse();

        command.Revert(ctx);

        sheet.ShowGridlines.Should().BeTrue();
        sheet.ShowHeadings.Should().BeFalse();
        sheet.ShowRulers.Should().BeTrue();
    }

    [Fact]
    public void SetWorksheetZoomCommand_SetsZoomAndUndoRestores()
    {
        var (_, sheet, ctx) = Setup();
        sheet.ZoomPercent = 75;

        var command = new SetWorksheetZoomCommand(sheet.Id, 125);

        command.Apply(ctx).Success.Should().BeTrue();
        sheet.ZoomPercent.Should().Be(125);

        command.Revert(ctx);

        sheet.ZoomPercent.Should().Be(75);
    }

    [Theory]
    [InlineData(9)]
    [InlineData(401)]
    public void SetWorksheetZoomCommand_RejectsUnsupportedZoom(int zoomPercent)
    {
        var (_, sheet, ctx) = Setup();
        sheet.ZoomPercent = 100;

        var outcome = new SetWorksheetZoomCommand(sheet.Id, zoomPercent).Apply(ctx);

        outcome.Success.Should().BeFalse();
        sheet.ZoomPercent.Should().Be(100);
    }

    [Fact]
    public void SetWorksheetShowFormulasCommand_SetsStateAndUndoRestores()
    {
        var (_, sheet, ctx) = Setup();
        sheet.ShowFormulas = false;

        var command = new SetWorksheetShowFormulasCommand(sheet.Id, true);

        command.Apply(ctx).Success.Should().BeTrue();
        sheet.ShowFormulas.Should().BeTrue();

        command.Revert(ctx);

        sheet.ShowFormulas.Should().BeFalse();
    }

    [Fact]
    public void SetFreezePanesCommand_ClearsExistingSplitPaneAndUndoRestoresIt()
    {
        var (_, sheet, ctx) = Setup();
        sheet.SplitRow = 12;
        sheet.SplitColumn = 4;

        var command = new SetFreezePanesCommand(sheet.Id, 1, 2);

        command.Apply(ctx).Success.Should().BeTrue();
        sheet.FrozenRows.Should().Be(1);
        sheet.FrozenCols.Should().Be(2);
        sheet.SplitRow.Should().BeNull();
        sheet.SplitColumn.Should().BeNull();

        command.Revert(ctx);

        sheet.FrozenRows.Should().Be(0);
        sheet.FrozenCols.Should().Be(0);
        sheet.SplitRow.Should().Be(12);
        sheet.SplitColumn.Should().Be(4);
    }

    [Fact]
    public void SetFreezePanesCommand_UnfreezeDoesNotClearExistingSplitPane()
    {
        var (_, sheet, ctx) = Setup();
        sheet.FrozenRows = 1;
        sheet.FrozenCols = 2;
        sheet.SplitRow = 12;
        sheet.SplitColumn = 4;

        var command = new SetFreezePanesCommand(sheet.Id, 0, 0);

        command.Apply(ctx).Success.Should().BeTrue();
        sheet.FrozenRows.Should().Be(0);
        sheet.FrozenCols.Should().Be(0);
        sheet.SplitRow.Should().Be(12);
        sheet.SplitColumn.Should().Be(4);
    }

}
