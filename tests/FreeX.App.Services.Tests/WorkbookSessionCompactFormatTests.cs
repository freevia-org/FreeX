using FluentAssertions;
using FreeX.Core.IO;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

public sealed class WorkbookSessionCompactFormatTests
{
    [Fact]
    public void ApplySelectedRangeCompactFormat_AppliesStyleBorderAndFontSizeAsSingleUndoableEdit()
    {
        var workbook = CreateWorkbook();
        var sheet = workbook.Sheets.Single();
        var a1 = new CellAddress(sheet.Id, 1, 1);
        var b2 = new CellAddress(sheet.Id, 2, 2);
        var fill = new CellColor(252, 228, 214);
        var expectedBorder = new CellBorder(BorderStyle.Thin, CellColor.Black);
        sheet.SetCell(a1, new TextValue("value"));
        var session = CreateSession(workbook);
        session.SelectRange(new GridRange(a1, b2));

        var result = session.ApplySelectedRangeCompactFormat(
            new StyleDiff(Bold: true, FillColor: fill, FontSize: 24),
            CellBorderPreset.Outside);

        result.Success.Should().BeTrue();
        session.IsDirty.Should().BeTrue();
        session.CanUndo.Should().BeTrue();
        session.ActiveCell.Should().Be(a1);
        session.SelectedRange.Should().Be(new GridRange(a1, b2));
        var a1Style = GetStyle(workbook, sheet, a1);
        a1Style.Bold.Should().BeTrue();
        a1Style.FillColor.Should().Be(fill);
        a1Style.FontSize.Should().Be(24);
        a1Style.BorderTop.Should().Be(expectedBorder);
        a1Style.BorderLeft.Should().Be(expectedBorder);
        var b2Style = GetStyle(workbook, sheet, b2);
        b2Style.Bold.Should().BeTrue();
        b2Style.FillColor.Should().Be(fill);
        b2Style.FontSize.Should().Be(24);
        b2Style.BorderRight.Should().Be(expectedBorder);
        b2Style.BorderBottom.Should().Be(expectedBorder);
        // Excel fits one line of Aptos Narrow 24 to 31pt (41.33px), above the flat estimate of 41px.
        // Row 2 holds no text, so it gets the flat estimate for the size.
        sheet.RowHeights[1].Should().BeApproximately(31 * 96.0 / 72.0, 0.01);
        sheet.RowHeights[2].Should().Be(41);

        var undo = session.UndoLastEdit();

        undo.Success.Should().BeTrue();
        session.CanUndo.Should().BeFalse();
        session.CanRedo.Should().BeTrue();
        GetStyle(workbook, sheet, a1).Should().Be(CellStyle.Default);
        sheet.GetStyleOnly(b2.Row, b2.Col).Should().BeNull();
        sheet.RowHeights.Should().BeEmpty();

        var redo = session.RedoLastEdit();

        redo.Success.Should().BeTrue();
        session.CanUndo.Should().BeTrue();
        session.CanRedo.Should().BeFalse();
        GetStyle(workbook, sheet, a1).FontSize.Should().Be(24);
        GetStyle(workbook, sheet, b2).BorderBottom.Should().Be(expectedBorder);
        // Excel fits one line of Aptos Narrow 24 to 31pt (41.33px), above the flat estimate of 41px.
        // Row 2 holds no text, so it gets the flat estimate for the size.
        sheet.RowHeights[1].Should().BeApproximately(31 * 96.0 / 72.0, 0.01);
        sheet.RowHeights[2].Should().Be(41);
    }

    [Fact]
    public void FormatCellsWrapAndOrientationFitContentAcrossGroupedSheets()
    {
        var workbook = CreateWorkbook();
        var first = workbook.Sheets.Single();
        var second = workbook.AddSheet("Second");
        foreach (var sheet in new[] { first, second })
        {
            sheet.DefaultColumnWidth = 8.43;
            sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue(new string('A', 48)));
            sheet.SetCell(new CellAddress(sheet.Id, 1, 3), new TextValue("short"));
            sheet.HiddenRows.Add(2);
            sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue(new string('B', 48)));
        }
        using var session = CreateSession(workbook);
        session.SelectAllVisibleSheets();
        var a = GridRange.Parse("A1:A2", first.Id);
        var c = GridRange.Parse("C1:C1", first.Id);
        session.SelectRanges(c, [a, c]);

        session.ApplySelectedRangeCompactFormat(new StyleDiff(WrapText: true, TextRotation: 45), null)
            .Success.Should().BeTrue();
        foreach (var sheet in new[] { first, second })
        {
            sheet.RowHeights[1].Should().BeGreaterThan(sheet.DefaultRowHeight);
            sheet.IsRowEffectivelyHidden(2).Should().BeTrue();
            workbook.GetStyle(sheet.GetCell(1, 1)!.StyleId).WrapText.Should().BeTrue();
            workbook.GetStyle(sheet.GetCell(1, 3)!.StyleId).TextRotation.Should().Be(45);
        }
        session.SelectedRanges.Should().Equal(a, c);
        session.UndoLastEdit().Success.Should().BeTrue();
        foreach (var sheet in new[] { first, second })
            sheet.RowHeights.Should().NotContainKey(1u);
    }

    [Fact]
    public void ApplySelectedRangeCompactFormat_PropagatesAcrossGroupedSheets()
    {
        var workbook = CreateWorkbook();
        var summary = workbook.Sheets.Single();
        var details = workbook.AddSheet("Details");
        var summaryA1 = new CellAddress(summary.Id, 1, 1);
        var summaryB2 = new CellAddress(summary.Id, 2, 2);
        var detailsA1 = new CellAddress(details.Id, 1, 1);
        var detailsB2 = new CellAddress(details.Id, 2, 2);
        SeedCells(summary, new GridRange(summaryA1, summaryB2));
        SeedCells(details, new GridRange(detailsA1, detailsB2));
        var expectedBorder = new CellBorder(BorderStyle.Thin, CellColor.Black);
        // Excel fits one line of Aptos Narrow 24 to 31pt (41.33px), above the flat estimate of 41px.
        var expectedRowHeight = 31 * 96.0 / 72.0;
        var session = CreateSession(workbook);
        session.SelectAllVisibleSheets();
        session.SelectRange(new GridRange(summaryA1, summaryB2));

        var result = session.ApplySelectedRangeCompactFormat(
            new StyleDiff(Italic: true, FontSize: 24),
            CellBorderPreset.Outside);

        result.Success.Should().BeTrue();
        GetStyle(workbook, summary, summaryA1).Italic.Should().BeTrue();
        GetStyle(workbook, summary, summaryA1).FontSize.Should().Be(24);
        GetStyle(workbook, summary, summaryA1).BorderTop.Should().Be(expectedBorder);
        GetStyle(workbook, details, detailsB2).Italic.Should().BeTrue();
        GetStyle(workbook, details, detailsB2).FontSize.Should().Be(24);
        GetStyle(workbook, details, detailsB2).BorderBottom.Should().Be(expectedBorder);
        summary.RowHeights[1].Should().BeApproximately(expectedRowHeight, 0.01);
        details.RowHeights[2].Should().BeApproximately(expectedRowHeight, 0.01);
        session.IsWorkbookGrouped.Should().BeTrue();

        var undo = session.UndoLastEdit();

        undo.Success.Should().BeTrue();
        GetStyle(workbook, summary, summaryA1).Should().Be(CellStyle.Default);
        GetStyle(workbook, details, detailsB2).Should().Be(CellStyle.Default);
        summary.RowHeights.Should().BeEmpty();
        details.RowHeights.Should().BeEmpty();
    }

    [Fact]
    public void ApplySelectedRangeCompactFormat_UsesRequestedBorderStyleAndColorForRangeRelativePreset()
    {
        var workbook = CreateWorkbook();
        var sheet = workbook.Sheets.Single();
        var a1 = new CellAddress(sheet.Id, 1, 1);
        var b2 = new CellAddress(sheet.Id, 2, 2);
        var borderColor = new CellColor(33, 115, 70);
        var expectedBorder = new CellBorder(BorderStyle.Double, borderColor);
        var session = CreateSession(workbook);
        session.SelectRange(new GridRange(a1, b2));

        var result = session.ApplySelectedRangeCompactFormat(
            new StyleDiff(),
            CellBorderPreset.Outside,
            BorderStyle.Double,
            borderColor);

        result.Success.Should().BeTrue();
        GetStyle(workbook, sheet, a1).BorderTop.Should().Be(expectedBorder);
        GetStyle(workbook, sheet, a1).BorderLeft.Should().Be(expectedBorder);
        GetStyle(workbook, sheet, b2).BorderRight.Should().Be(expectedBorder);
        GetStyle(workbook, sheet, b2).BorderBottom.Should().Be(expectedBorder);
    }

    [Fact]
    public void ApplySelectedRangeCompactFormat_UsesRequestedBorderStyleAndColorForInsidePreset()
    {
        var workbook = CreateWorkbook();
        var sheet = workbook.Sheets.Single();
        var a1 = new CellAddress(sheet.Id, 1, 1);
        var b2 = new CellAddress(sheet.Id, 2, 2);
        var borderColor = new CellColor(112, 48, 160);
        var expectedBorder = new CellBorder(BorderStyle.Dashed, borderColor);
        var session = CreateSession(workbook);
        session.SelectRange(new GridRange(a1, b2));

        var result = session.ApplySelectedRangeCompactFormat(
            new StyleDiff(),
            CellBorderPreset.Inside,
            BorderStyle.Dashed,
            borderColor);

        result.Success.Should().BeTrue();
        var a1Style = GetStyle(workbook, sheet, a1);
        a1Style.BorderTop.Should().Be(new CellBorder(BorderStyle.None));
        a1Style.BorderLeft.Should().Be(new CellBorder(BorderStyle.None));
        a1Style.BorderRight.Should().Be(expectedBorder);
        a1Style.BorderBottom.Should().Be(expectedBorder);
        var b2Style = GetStyle(workbook, sheet, b2);
        b2Style.BorderTop.Should().Be(expectedBorder);
        b2Style.BorderLeft.Should().Be(expectedBorder);
        b2Style.BorderRight.Should().Be(new CellBorder(BorderStyle.None));
        b2Style.BorderBottom.Should().Be(new CellBorder(BorderStyle.None));
    }

    [Fact]
    public void ApplySelectedRangeCompactFormat_MergesWithoutCenteringAndUndoRestoresCells()
    {
        var workbook = CreateWorkbook();
        var sheet = workbook.Sheets.Single();
        var a1 = new CellAddress(sheet.Id, 1, 1);
        var b2 = new CellAddress(sheet.Id, 2, 2);
        var range = new GridRange(a1, b2);
        sheet.SetCell(a1, new TextValue("kept"));
        sheet.SetCell(b2, new TextValue("restored"));
        var session = CreateSession(workbook);
        session.SelectRange(range);

        var result = session.ApplySelectedRangeCompactFormat(
            new StyleDiff(),
            borderPreset: null,
            mergeCells: true);

        result.Success.Should().BeTrue();
        sheet.MergedRegions.Should().Contain(range);
        sheet.GetValue(b2).Should().Be(BlankValue.Instance);
        GetStyle(workbook, sheet, a1).HorizontalAlignment.Should().Be(HorizontalAlignment.General);
        session.SelectedRange.Should().Be(range);
        session.IsDirty.Should().BeTrue();
        session.CanUndo.Should().BeTrue();

        var undo = session.UndoLastEdit();

        undo.Success.Should().BeTrue();
        sheet.MergedRegions.Should().BeEmpty();
        sheet.GetValue(b2).Should().Be(new TextValue("restored"));
    }

    [Fact]
    public void ApplySelectedRangeCompactFormat_ConcatenateMergeCombinesContentWithoutCentering()
    {
        var workbook = CreateWorkbook();
        var sheet = workbook.Sheets.Single();
        var a1 = new CellAddress(sheet.Id, 1, 1);
        var b1 = new CellAddress(sheet.Id, 1, 2);
        var b2 = new CellAddress(sheet.Id, 2, 2);
        var range = new GridRange(a1, b2);
        sheet.SetCell(a1, new TextValue("kept"));
        sheet.SetCell(b1, new TextValue("middle"));
        sheet.SetCell(b2, new TextValue("last"));
        var session = CreateSession(workbook);
        session.SelectRange(range);

        var result = session.ApplySelectedRangeCompactFormat(
            new StyleDiff(),
            borderPreset: null,
            mergeCells: true,
            mergeContentResolution: MergeCellContentResolution.ConcatenateAllCells);

        result.Success.Should().BeTrue();
        sheet.MergedRegions.Should().Contain(range);
        sheet.GetValue(a1).Should().Be(new TextValue("kept middle last"));
        sheet.GetValue(b1).Should().Be(BlankValue.Instance);
        sheet.GetValue(b2).Should().Be(BlankValue.Instance);
        GetStyle(workbook, sheet, a1).HorizontalAlignment.Should().Be(HorizontalAlignment.General);

        var undo = session.UndoLastEdit();

        undo.Success.Should().BeTrue();
        sheet.MergedRegions.Should().BeEmpty();
        sheet.GetValue(a1).Should().Be(new TextValue("kept"));
        sheet.GetValue(b1).Should().Be(new TextValue("middle"));
        sheet.GetValue(b2).Should().Be(new TextValue("last"));
    }

    [Fact]
    public void ApplySelectedRangeCompactFormat_UnmergesOverlappingRegionAndUndoRestoresMerge()
    {
        var workbook = CreateWorkbook();
        var sheet = workbook.Sheets.Single();
        var a1 = new CellAddress(sheet.Id, 1, 1);
        var b2 = new CellAddress(sheet.Id, 2, 2);
        var range = new GridRange(a1, b2);
        sheet.AddMergedRegion(range);
        var session = CreateSession(workbook);
        session.SelectCell(b2);

        var result = session.ApplySelectedRangeCompactFormat(
            new StyleDiff(),
            borderPreset: null,
            mergeCells: false);

        result.Success.Should().BeTrue();
        sheet.MergedRegions.Should().BeEmpty();
        session.SelectedRange.Should().Be(new GridRange(b2, b2));
        session.IsDirty.Should().BeTrue();
        session.CanUndo.Should().BeTrue();

        var undo = session.UndoLastEdit();

        undo.Success.Should().BeTrue();
        sheet.MergedRegions.Should().Contain(range);
    }

    [Fact]
    public void ApplySelectedRangeCompactFormat_MergeCellsPropagatesAcrossGroupedSheets()
    {
        var workbook = CreateWorkbook();
        var summary = workbook.Sheets.Single();
        var details = workbook.AddSheet("Details");
        var summaryA1 = new CellAddress(summary.Id, 1, 1);
        var summaryB2 = new CellAddress(summary.Id, 2, 2);
        var detailsA1 = new CellAddress(details.Id, 1, 1);
        var detailsB2 = new CellAddress(details.Id, 2, 2);
        var session = CreateSession(workbook);
        session.SelectAllVisibleSheets();
        session.SelectRange(new GridRange(summaryA1, summaryB2));

        var result = session.ApplySelectedRangeCompactFormat(
            new StyleDiff(),
            borderPreset: null,
            mergeCells: true);

        result.Success.Should().BeTrue();
        summary.MergedRegions.Should().Contain(new GridRange(summaryA1, summaryB2));
        details.MergedRegions.Should().Contain(new GridRange(detailsA1, detailsB2));
        session.IsWorkbookGrouped.Should().BeTrue();

        var undo = session.UndoLastEdit();

        undo.Success.Should().BeTrue();
        summary.MergedRegions.Should().BeEmpty();
        details.MergedRegions.Should().BeEmpty();
    }

    [Fact]
    public void ApplySelectedRangeCompactFormat_EmptyRequestSucceedsWithoutDirtyingWorkbook()
    {
        var workbook = CreateWorkbook();
        var sheet = workbook.Sheets.Single();
        var a1 = new CellAddress(sheet.Id, 1, 1);
        var session = CreateSession(workbook);
        session.SelectCell(a1);

        var result = session.ApplySelectedRangeCompactFormat(new StyleDiff(), borderPreset: null);

        result.Success.Should().BeTrue();
        session.IsDirty.Should().BeFalse();
        session.CanUndo.Should().BeFalse();
        sheet.GetCell(a1).Should().BeNull();
        sheet.GetStyleOnly(a1.Row, a1.Col).Should().BeNull();
    }

    private static WorkbookSession CreateSession(Workbook workbook) =>
        new WorkbookSessionFactory().Create(
            new StartupWorkbookLoadResult(workbook, "Book.fxl", "Opened .fxl.", IsFallback: false),
            viewportHeight: 240,
            viewportWidth: 320);

    private static CellStyle GetStyle(Workbook workbook, Sheet sheet, CellAddress address)
    {
        var styleId = sheet.GetCell(address)?.StyleId ??
            sheet.GetStyleOnly(address.Row, address.Col) ??
            StyleId.Default;
        return workbook.GetStyle(styleId);
    }

    private static Workbook CreateWorkbook()
    {
        var workbook = new Workbook("Book");
        workbook.AddSheet("Sheet1");
        workbook.ActiveSheetIndex = 0;
        return workbook;
    }

    private static void SeedCells(Sheet sheet, GridRange range)
    {
        foreach (var address in range.AllCells())
            sheet.SetCell(address, new TextValue($"{address.Row},{address.Col}"));
    }
}
