using FreeX.Core.Calc;
using FreeX.Core.Model;
using FluentAssertions;
using Xunit;

namespace FreeX.Core.Calc.Tests;

public class ViewportStyleTests
{
    [Theory]
    [InlineData("cell")]
    [InlineData("row")]
    [InlineData("column")]
    public void ResolveDisplayCell_ProjectsBlankStyledCells(string source)
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var address = new CellAddress(sheet.Id, 5, 2);
        var color = new CellColor(20, 40, 60);
        var styleId = workbook.RegisterStyle(new CellStyle { Bold = true, FillColor = color });
        if (source == "cell")
            sheet.SetStyleOnly(address.Row, address.Col, styleId);
        else if (source == "row")
            sheet.RowStyles[address.Row] = styleId;
        else
            sheet.ColumnStyles[address.Col] = styleId;

        var resolved = new ViewportService().ResolveDisplayCell(workbook, address)!.Value;
        resolved.DisplayText.Should().BeEmpty();
        resolved.Style!.Bold.Should().BeTrue();
        resolved.Style.FillColor.Should().Be(color);
        sheet.GetCell(address).Should().BeNull();
    }

    [Fact]
    public void ResolveDisplayCell_ProjectsConditionalFormattingOnBlankCells()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var address = new CellAddress(sheet.Id, 5, 2);
        var color = new CellColor(20, 40, 60);
        sheet.ConditionalFormats.Add(new ConditionalFormat
        {
            AppliesTo = new GridRange(address, address),
            RuleType = CfRuleType.Blanks,
            FormatIfTrue = new CellStyle { FillColor = color }
        });

        var viewport = new ViewportService();
        viewport.ResolveDisplayCell(workbook, address)!.Value.Style!.FillColor.Should().Be(color);
        viewport.ResolveDisplayCellWithoutConditionalFormats(workbook, address).Should().BeNull();
        viewport.ResolveDisplayCell(workbook, new CellAddress(sheet.Id, 6, 3)).Should().BeNull();
    }

    [Fact]
    public void ResolveWithoutConditionalFormats_PreservesStoredFormattingAndValue()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var address = new CellAddress(sheet.Id, 1, 1);
        var cell = Cell.FromValue(new NumberValue(0.75));
        cell.StyleId = workbook.RegisterStyle(new CellStyle { NumberFormat = "0.00", FillColor = new CellColor(20, 40, 60) });
        sheet.SetCell(address, cell);
        sheet.ConditionalFormats.Add(new ConditionalFormat
        {
            AppliesTo = new GridRange(address, address), RuleType = CfRuleType.CellValue,
            Operator = CfOperator.GreaterThan, Value1 = "0",
            FormatIfTrue = new CellStyle { Bold = true, FillColor = new CellColor(200, 30, 40) }
        });
        sheet.ConditionalFormats.Add(new ConditionalFormat
        {
            AppliesTo = new GridRange(address, address), RuleType = CfRuleType.DataBar, Priority = 2
        });
        var viewport = new ViewportService();
        var normal = viewport.ResolveDisplayCell(workbook, address)!.Value;
        var stored = viewport.ResolveDisplayCellWithoutConditionalFormats(workbook, address)!.Value;
        normal.Style!.Bold.Should().BeTrue();
        normal.ConditionalDataBar.Should().NotBeNull();
        stored.Style!.Bold.Should().BeFalse();
        stored.Style.FillColor.Should().Be(new CellColor(20, 40, 60));
        stored.DisplayText.Should().Be("0.75");
        stored.ConditionalDataBar.Should().BeNull();
        stored.ConditionalIcon.Should().BeNull();
        sheet.ConditionalFormats.Should().HaveCount(2);
        viewport.ResolveDisplayCell(workbook, address)!.Value.Style!.Bold.Should().BeTrue();
    }

    [Fact]
    public void GetViewport_CellWithBoldStyle_PopulatesStyleOnDisplayCell()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var style = new CellStyle { Bold = true };
        var styleId = workbook.RegisterStyle(style);

        var cell = Cell.FromValue(new NumberValue(1));
        cell.StyleId = styleId;
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), cell);

        var svc = new ViewportService();
        var vp = svc.GetViewport(workbook, sheet.Id,
            new ViewportRequest(1, 1, 500, 500));

        var dc = vp.Cells.Single(c => c.Row == 1 && c.Col == 1);
        Assert.NotNull(dc.Style);
        Assert.True(dc.Style!.Bold);
    }

    [Fact]
    public void GetViewport_CellWithDefaultStyle_StyleIsDefault()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1),
            Cell.FromValue(new NumberValue(42)));

        var svc = new ViewportService();
        var vp = svc.GetViewport(workbook, sheet.Id,
            new ViewportRequest(1, 1, 500, 500));

        var dc = vp.Cells.Single(c => c.Row == 1 && c.Col == 1);
        Assert.NotNull(dc.Style);
        Assert.False(dc.Style!.Bold);
    }

    [Fact]
    public void GetViewport_AccountingFormatUsesColumnWidthForFillSpacing()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.ColumnWidths[1] = 14;
        var style = new CellStyle { NumberFormat = "_($* #,##0.00_);_($* (#,##0.00);_($* \"-\"??_);_(@_)" };
        var styleId = workbook.RegisterStyle(style);
        var cell = Cell.FromValue(new NumberValue(1234.5));
        cell.StyleId = styleId;
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), cell);

        var svc = new ViewportService();
        var vp = svc.GetViewport(workbook, sheet.Id, new ViewportRequest(1, 1, 500, 500));

        vp.Cells.Single(c => c.Row == 1 && c.Col == 1).DisplayText
            .Should().Be(" $   1,234.50 "); // Excel keeps the _( and _) skip spaces at the edges
    }

    [Fact]
    public void GetViewport_NumberFormatColorUsesWorkbookIndexedColorPalette()
    {
        var workbook = new Workbook("test");
        workbook.IndexedColors.SetColor(5, CellColor.FromArgb(1, 2, 3));
        var sheet = workbook.AddSheet("Sheet1");
        var style = new CellStyle { NumberFormat = "[Color 5]0.0" };
        var styleId = workbook.RegisterStyle(style);
        var cell = Cell.FromValue(new NumberValue(12.5));
        cell.StyleId = styleId;
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), cell);

        var svc = new ViewportService();
        var vp = svc.GetViewport(workbook, sheet.Id, new ViewportRequest(1, 1, 500, 500));

        var displayCell = vp.Cells.Single(c => c.Row == 1 && c.Col == 1);
        displayCell.DisplayText.Should().Be("12.5");
        displayCell.Style!.FontColor.Should().Be(CellColor.FromArgb(1, 2, 3));
    }

    [Fact]
    public void GetViewport_NumberFormatColorUsesWorkbookTheme()
    {
        var workbook = new Workbook("test")
        {
            Theme = WorkbookTheme.Office.WithColor(
                WorkbookThemeColorSlot.Accent2,
                CellColor.FromArgb(0x21, 0x43, 0x65))
        };
        var sheet = workbook.AddSheet("Sheet1");
        var style = new CellStyle { NumberFormat = "[ThemeAccent2]0.0" };
        var styleId = workbook.RegisterStyle(style);
        var cell = Cell.FromValue(new NumberValue(12.5));
        cell.StyleId = styleId;
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), cell);

        var svc = new ViewportService();
        var vp = svc.GetViewport(workbook, sheet.Id, new ViewportRequest(1, 1, 500, 500));

        var displayCell = vp.Cells.Single(c => c.Row == 1 && c.Col == 1);
        displayCell.DisplayText.Should().Be("12.5");
        displayCell.Style!.FontColor.Should().Be(CellColor.FromArgb(0x21, 0x43, 0x65));
    }

    [Fact]
    public void GetViewport_NumberFormatColorUsesTintedWorkbookTheme()
    {
        var workbook = new Workbook("test")
        {
            Theme = WorkbookTheme.Office.WithColor(
                WorkbookThemeColorSlot.Accent2,
                CellColor.FromArgb(0x20, 0x40, 0x60))
        };
        var sheet = workbook.AddSheet("Sheet1");
        var style = new CellStyle { NumberFormat = "[ThemeAccent2Tint50]0.0" };
        var styleId = workbook.RegisterStyle(style);
        var cell = Cell.FromValue(new NumberValue(12.5));
        cell.StyleId = styleId;
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), cell);

        var svc = new ViewportService();
        var vp = svc.GetViewport(workbook, sheet.Id, new ViewportRequest(1, 1, 500, 500));

        var displayCell = vp.Cells.Single(c => c.Row == 1 && c.Col == 1);
        displayCell.DisplayText.Should().Be("12.5");
        displayCell.Style!.FontColor.Should().Be(CellColor.FromArgb(0x70, 0x9F, 0xCF));
    }

    [Fact]
    public void GetViewport_ReusedStyleIdKeepsNumberFormatColorsPerCell()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var styleId = workbook.RegisterStyle(new CellStyle { NumberFormat = "[Red][<0]0.00;[Blue]0.00" });

        var negativeCell = Cell.FromValue(new NumberValue(-2.5));
        negativeCell.StyleId = styleId;
        var positiveCell = Cell.FromValue(new NumberValue(2.5));
        positiveCell.StyleId = styleId;
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), negativeCell);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), positiveCell);

        var viewport = new ViewportService().GetViewport(workbook, sheet.Id, new ViewportRequest(1, 1, 500, 500));

        var negative = viewport.Cells.Single(c => c.Row == 1 && c.Col == 1);
        var positive = viewport.Cells.Single(c => c.Row == 1 && c.Col == 2);
        negative.DisplayText.Should().Be("2.50"); // Excel: a [<0] section drops the implicit minus
        positive.DisplayText.Should().Be("2.50");
        negative.Style!.FontColor.Should().Be(CellColor.FromArgb(255, 0, 0));
        // [Blue] maps to the Excel legacy palette pure blue (#0000FF = RGB 0,0,255),
        // not the Office brand blue #0070C0 that was previously (incorrectly) used.
        positive.Style!.FontColor.Should().Be(CellColor.FromArgb(0, 0, 255));
        negative.Style.Should().NotBeSameAs(positive.Style);
    }

    [Fact]
    public void GetViewport_CommentOnlyCell_PopulatesDisplayCellWithCommentIndicator()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var address = new CellAddress(sheet.Id, 2, 2);
        sheet.Comments[address] = "Review total";

        var svc = new ViewportService();
        var vp = svc.GetViewport(workbook, sheet.Id, new ViewportRequest(1, 1, 500, 500));

        var dc = vp.Cells.Single(c => c.Row == 2 && c.Col == 2);
        dc.HasComment.Should().BeTrue();
        dc.CommentDisplay.Should().NotBeNull();
        dc.CommentDisplay!.Kind.Should().Be(CellCommentDisplayKind.Note);
        dc.CommentDisplay.Title.Should().Be("Note");
        dc.CommentDisplay.Body.Should().Be("Review total");
        dc.DisplayText.Should().BeEmpty();
    }

    [Fact]
    public void GetViewport_ThreadedCommentOnlyCell_PopulatesDisplayCellWithCommentPreview()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var address = new CellAddress(sheet.Id, 3, 3);
        sheet.ThreadedComments[address] = new ThreadedComment("Root review", "Quinn")
        {
            Replies = [new CommentReply("Looks good", "Codex")]
        };

        var vp = new ViewportService().GetViewport(workbook, sheet.Id, new ViewportRequest(1, 1, 500, 500));

        var dc = vp.Cells.Single(c => c.Row == 3 && c.Col == 3);
        dc.HasComment.Should().BeTrue();
        dc.CommentDisplay.Should().NotBeNull();
        dc.CommentDisplay!.Kind.Should().Be(CellCommentDisplayKind.ThreadedComment);
        dc.CommentDisplay.Title.Should().Be("Comment");
        dc.CommentDisplay.Body.Should().Contain("Quinn: Root review");
        dc.CommentDisplay.Body.Should().Contain("Codex: Looks good");
        dc.DisplayText.Should().BeEmpty();
    }

    [Fact]
    public void GetViewport_CellWithNoteAndThreadedComment_CombinesPreviewBody()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var address = new CellAddress(sheet.Id, 4, 4);
        sheet.Comments[address] = "Legacy note";
        sheet.ThreadedComments[address] = new ThreadedComment("Thread body", "FreeX")
        {
            IsResolved = true
        };

        var vp = new ViewportService().GetViewport(workbook, sheet.Id, new ViewportRequest(1, 1, 500, 500));

        var dc = vp.Cells.Single(c => c.Row == 4 && c.Col == 4);
        dc.HasComment.Should().BeTrue();
        dc.CommentDisplay.Should().NotBeNull();
        dc.CommentDisplay!.Kind.Should().Be(CellCommentDisplayKind.Mixed);
        dc.CommentDisplay.Title.Should().Be("Resolved comment and note");
        dc.CommentDisplay.IsResolved.Should().BeTrue();
        dc.CommentDisplay.Body.Should().Contain("Note:");
        dc.CommentDisplay.Body.Should().Contain("Legacy note");
        dc.CommentDisplay.Body.Should().Contain("Comment:");
        dc.CommentDisplay.Body.Should().Contain("FreeX: Thread body");
    }

    [Fact]
    public void FrozenViewportMetrics_AvoidLinqListMaterialization()
    {
        var source = CalcSourceTestSupport.ReadCalcSource("ViewportService.Metrics.cs");
        var frozenMetricHelpers = source[
            source.IndexOf("private static IReadOnlyList<RowMetric> BuildFrozenAwareRowMetrics", StringComparison.Ordinal)..
            source.IndexOf("private static IReadOnlyList<RowMetric> BuildRowMetrics", StringComparison.Ordinal)];

        frozenMetricHelpers.Should().Contain("CombineRowsWithOffset(");
        frozenMetricHelpers.Should().Contain("CombineColumnsWithOffset(");
        frozenMetricHelpers.Should().Contain("SumRowHeights(pinnedRows)");
        frozenMetricHelpers.Should().Contain("SumColumnWidths(pinnedColumns)");
        frozenMetricHelpers.Should().Contain("new List<RowMetric>(pinnedRows.Count + bodyRows.Count)");
        frozenMetricHelpers.Should().Contain("new List<ColMetric>(pinnedColumns.Count + bodyColumns.Count)");
        frozenMetricHelpers.Should().NotContain("OffsetRows(");
        frozenMetricHelpers.Should().NotContain("OffsetColumns(");
        frozenMetricHelpers.Should().NotContain("Concat(");
        frozenMetricHelpers.Should().NotContain(".Sum(");
        frozenMetricHelpers.Should().NotContain(".Select(");
        frozenMetricHelpers.Should().NotContain(".ToList()");
    }

    [Fact]
    public void DefaultViewportMetrics_UseLazyListsBeforeAllocatingMetricObjects()
    {
        var metricsSource = CalcSourceTestSupport.ReadCalcSource("ViewportService.Metrics.cs");
        var viewportSource = CalcSourceTestSupport.ReadCalcSource("ViewportService.cs");
        var rowMetrics = metricsSource[
            metricsSource.IndexOf("private static IReadOnlyList<RowMetric> BuildRowMetrics", StringComparison.Ordinal)..
            metricsSource.IndexOf("private static IReadOnlyList<ColMetric> BuildColMetrics", StringComparison.Ordinal)];
        var colMetrics = metricsSource[
            metricsSource.IndexOf("private static IReadOnlyList<ColMetric> BuildColMetrics", StringComparison.Ordinal)..
            metricsSource.IndexOf("private static IReadOnlyList<RowMetric>? TryCreateDefaultRowMetrics", StringComparison.Ordinal)];
        var getViewport = viewportSource[
            viewportSource.IndexOf("public ViewportModel GetViewport", StringComparison.Ordinal)..
            viewportSource.IndexOf("private static IReadOnlyList<RowMetric> MaterializeRowMetrics", StringComparison.Ordinal)];

        rowMetrics.Should().Contain("TryCreateDefaultRowMetrics(");
        rowMetrics.IndexOf("TryCreateDefaultRowMetrics", StringComparison.Ordinal)
            .Should()
            .BeLessThan(rowMetrics.IndexOf("new List<RowMetric>", StringComparison.Ordinal));
        colMetrics.Should().Contain("TryCreateDefaultColMetrics(");
        colMetrics.IndexOf("TryCreateDefaultColMetrics", StringComparison.Ordinal)
            .Should()
            .BeLessThan(colMetrics.IndexOf("new List<ColMetric>", StringComparison.Ordinal));
        metricsSource.Should().Contain("private sealed class DefaultRowMetricList : IReadOnlyList<RowMetric>");
        metricsSource.Should().Contain("private sealed class DefaultColMetricList : IReadOnlyList<ColMetric>");
        getViewport.Should().Contain("MaterializeRowMetrics(rowMetrics)");
        getViewport.Should().Contain("MaterializeColMetrics(colMetrics)");
        getViewport.IndexOf("UsedRangeOverlapsVisibleMetrics", StringComparison.Ordinal)
            .Should()
            .BeLessThan(getViewport.IndexOf("MaterializeRowMetrics(rowMetrics)", StringComparison.Ordinal));
    }

    [Fact]
    public void TerminalViewportMetrics_SkipDefaultSheetBackwardProbeBeforeAllocatingLists()
    {
        var source = CalcSourceTestSupport.ReadCalcSource("ViewportService.Metrics.cs");
        var terminalRowMetrics = source[
            source.IndexOf("private static List<RowMetric>? BuildTerminalRowMetrics", StringComparison.Ordinal)..
            source.IndexOf("private static bool CanSkipDefaultTerminalRowMetrics", StringComparison.Ordinal)];
        var terminalColMetrics = source[
            source.IndexOf("private static List<ColMetric>? BuildTerminalColMetrics", StringComparison.Ordinal)..
            source.IndexOf("private static bool CanSkipDefaultTerminalColMetrics", StringComparison.Ordinal)];

        terminalRowMetrics.IndexOf("CanSkipDefaultTerminalRowMetrics", StringComparison.Ordinal)
            .Should().BeLessThan(terminalRowMetrics.IndexOf("new List<(uint Row, double Height)>", StringComparison.Ordinal));
        terminalColMetrics.IndexOf("CanSkipDefaultTerminalColMetrics", StringComparison.Ordinal)
            .Should().BeLessThan(terminalColMetrics.IndexOf("new List<(uint Col, double Width)>", StringComparison.Ordinal));
    }

    [Fact]
    public void GetViewport_AboveAverageCF_HighlightsCellsAboveAverage()
    {
        // Arrange: three cells with values 10, 20, 30 — average = 20
        var workbook = new Workbook("T");
        var sheet = workbook.AddSheet("S");
        var sheetId = sheet.Id;

        sheet.SetCell(new CellAddress(sheetId, 1, 1), Cell.FromValue(new NumberValue(10)));
        sheet.SetCell(new CellAddress(sheetId, 2, 1), Cell.FromValue(new NumberValue(20)));
        sheet.SetCell(new CellAddress(sheetId, 3, 1), Cell.FromValue(new NumberValue(30)));

        var boldStyle = new CellStyle { Bold = true };
        var cf = new ConditionalFormat
        {
            AppliesTo    = new GridRange(
                new CellAddress(sheetId, 1, 1),
                new CellAddress(sheetId, 3, 1)),
            Priority     = 1,
            RuleType     = CfRuleType.AboveAverage,
            AboveAverage = true,
            FormatIfTrue = boldStyle
        };
        sheet.ConditionalFormats.Add(cf);

        // Act
        var svc = new ViewportService();
        var vp = svc.GetViewport(workbook, sheetId, new ViewportRequest(1, 1, 500, 500));

        // Assert: 30 > 20 (above average) → bold; 10 < 20 → not bold; 20 == 20 → not bold (not strictly above)
        vp.Cells.Single(c => c.Row == 3 && c.Col == 1).Style!.Bold
            .Should().BeTrue("value 30 is above the average of 20");
        vp.Cells.Single(c => c.Row == 1 && c.Col == 1).Style!.Bold
            .Should().BeFalse("value 10 is below the average of 20");
        vp.Cells.Single(c => c.Row == 2 && c.Col == 1).Style!.Bold
            .Should().BeFalse("value 20 equals the average, not strictly above");
    }

    // R136-io-worksheet-props-col-row-default-style: a sheet can have a column/row default style
    // (Sheet.ColumnStyles/RowStyles) with NO legacy per-cell style-only entries at all -- in that
    // case sheet.HasStyleOnlyCells is false, and the viewport's fast-path guard
    // (hasAnyStyleOnlyCells in ViewportService) must still consult GetStyleOnly for empty cells, or
    // the live spreadsheet grid would render an empty formatted cell as unformatted even though
    // display formatters/print layout/cell-entry seeding all resolve it correctly.
    [Fact]
    public void GetViewport_EmptyCellWithOnlyColumnDefaultStyle_PopulatesStyleOnDisplayCell()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var style = new CellStyle { NumberFormat = "0.0000%" };
        var styleId = workbook.RegisterStyle(style);
        sheet.ColumnStyles[4] = styleId;
        // No legacy style-only entries anywhere on the sheet -- sheet.HasStyleOnlyCells is false.
        sheet.HasStyleOnlyCells.Should().BeFalse();

        var svc = new ViewportService();
        var vp = svc.GetViewport(workbook, sheet.Id, new ViewportRequest(1, 1, 500, 500));

        var dc = vp.Cells.SingleOrDefault(c => c.Row == 5 && c.Col == 4);
        dc.Should().NotBeNull(
            "the viewport must surface a resolved style for an empty cell relying solely on the " +
            "sheet's column default -- not skip it because there are no legacy style-only entries");
        dc!.Style!.NumberFormat.Should().Be("0.0000%");
    }

    [Fact]
    public void GetViewport_EmptyCellWithOnlyRowDefaultStyle_PopulatesStyleOnDisplayCell()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var style = new CellStyle { NumberFormat = "\"$\"0.0000" };
        var styleId = workbook.RegisterStyle(style);
        sheet.RowStyles[7] = styleId;
        sheet.HasStyleOnlyCells.Should().BeFalse();

        var svc = new ViewportService();
        var vp = svc.GetViewport(workbook, sheet.Id, new ViewportRequest(1, 1, 500, 500));

        var dc = vp.Cells.SingleOrDefault(c => c.Row == 7 && c.Col == 2);
        dc.Should().NotBeNull("the viewport must surface a resolved style for an empty cell relying solely on the sheet's row default");
        dc!.Style!.NumberFormat.Should().Be("\"$\"0.0000");
    }

    [Fact]
    public void GetViewport_EmptyCellInUnstyledColumn_NoRegression_NotSurfacedWithSpuriousStyle()
    {
        // Sibling no-regression: a sheet with no style-only cells, no column/row defaults, and no
        // comments/conditional formats must still take the original fast-path skip -- an ordinary
        // empty cell must not appear in the viewport with a synthesized style.
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.ColumnWidths[4] = 25; // a real custom width, but no style at all

        var svc = new ViewportService();
        var vp = svc.GetViewport(workbook, sheet.Id, new ViewportRequest(1, 1, 500, 500));

        vp.Cells.Any(c => c.Row == 5 && c.Col == 4).Should().BeFalse(
            "an ordinary empty cell with no style source at all must not be materialized in the viewport");
    }
}
