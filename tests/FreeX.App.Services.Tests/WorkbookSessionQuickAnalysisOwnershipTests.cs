using FluentAssertions;
using FreeX.App.Presentation.QuickAnalysis;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

public sealed class WorkbookSessionQuickAnalysisOwnershipTests
{
    [Fact]
    public void ExecuteQuickAnalysisPercentTotal_FormatsResultsAndRestoresDestinationStylesOnUndoRedo()
    {
        using var session = new WorkbookSessionFactory().CreateNew(240, 320);
        var sheet = session.ActiveSheet;
        var range = Range(sheet.Id, 1, 1, 3, 2);
        SeedNumericRange(sheet, range);
        var target = new CellAddress(sheet.Id, 1, 3);
        var originalStyle = session.Workbook.GetStyle(StyleId.Default).Clone();
        originalStyle.Bold = true;
        originalStyle.NumberFormat = "0.00";
        var originalStyleId = session.Workbook.RegisterStyle(originalStyle);
        sheet.SetStyleOnly(target.Row, target.Col, originalStyleId);
        session.SelectRange(range);

        var result = session.ExecuteQuickAnalysisTotal(Operation(session, "total.percenttotal"));

        result.Success.Should().BeTrue(result.ErrorMessage);
        sheet.GetCell(target)!.FormulaText.Should().Be("SUM(A1:B1)/SUM($A$1:$B$3)");
        var formatted = session.Workbook.GetStyle(sheet.GetEffectiveStyleId(target.Row, target.Col));
        formatted.NumberFormat.Should().Be("0%");
        formatted.Bold.Should().BeTrue();
        session.Workbook.GetStyle(sheet.GetEffectiveStyleId(2, 3)).NumberFormat.Should().Be("0%");

        session.UndoLastEdit().Success.Should().BeTrue();
        sheet.GetCell(target).Should().BeNull();
        sheet.GetEffectiveStyleId(target.Row, target.Col).Should().Be(originalStyleId);
        session.RedoLastEdit().Success.Should().BeTrue();
        sheet.GetCell(target)!.FormulaText.Should().Be("SUM(A1:B1)/SUM($A$1:$B$3)");
        session.Workbook.GetStyle(sheet.GetEffectiveStyleId(target.Row, target.Col)).NumberFormat.Should().Be("0%");
    }

    [Theory]
    [InlineData("total.sum", 2u, 3u, "SUM(A2:B2)", 3)]
    [InlineData("total.percenttotal", 2u, 3u, "SUM(A2:B2)/SUM($A$2:$B$4)", 3)]
    [InlineData("total.runningtotal", 4u, 3u, "SUM($A$2:$B$4)", 3)]
    [InlineData("total.sum.row", 6u, 1u, "SUM(A2:A4)", 2)]
    public void ExecuteQuickAnalysisTotal_ExcludesTableHeaderAndTotals(
        string itemId, uint targetRow, uint targetCol, string formula, int count)
    {
        using var session = new WorkbookSessionFactory().CreateNew(240, 320);
        var sheet = session.ActiveSheet;
        var range = Range(sheet.Id, 1, 1, 5, 2);
        sheet.StructuredTables.Add(new StructuredTableModel
        {
            Id = 1, Name = "Sales", DisplayName = "Sales", Range = range,
            HeaderRowCount = 1, TotalsRowShown = true, TotalsRowCount = 1
        });
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("First"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Second"));
        SeedNumericRange(sheet, Range(sheet.Id, 2, 1, 5, 2));
        session.SelectRange(range);

        var result = session.ExecuteQuickAnalysisTotal(Operation(session, itemId));

        result.Success.Should().BeTrue(result.ErrorMessage);
        result.AppliedItemCount.Should().Be(count);
        var expectedSelection = itemId.EndsWith(".row", StringComparison.Ordinal)
            ? new CellAddress(sheet.Id, targetRow, 2)
            : new CellAddress(sheet.Id, 4, targetCol);
        result.SelectedCell.Should().Be(expectedSelection);
        session.ActiveCell.Should().Be(expectedSelection);
        sheet.GetCell(new CellAddress(sheet.Id, targetRow, targetCol))!.FormulaText.Should().Be(formula);
        sheet.GetCell(new CellAddress(sheet.Id, 1, 3)).Should().BeNull();
        sheet.GetCell(new CellAddress(sheet.Id, 5, 3)).Should().BeNull();
        sheet.StructuredTables.Single().Range.Should().Be(range);
        session.UndoLastEdit().Success.Should().BeTrue();
        sheet.GetCell(new CellAddress(sheet.Id, targetRow, targetCol)).Should().BeNull();
    }

    [Fact]
    public void ExecuteQuickAnalysisTotal_RejectsDestinationInsideTable()
    {
        using var session = new WorkbookSessionFactory().CreateNew(240, 320);
        var sheet = session.ActiveSheet;
        var tableRange = Range(sheet.Id, 1, 1, 4, 3);
        sheet.StructuredTables.Add(new StructuredTableModel
        {
            Id = 1, Name = "Sales", DisplayName = "Sales", Range = tableRange, HeaderRowCount = 1
        });
        SeedNumericRange(sheet, tableRange);
        session.SelectRange(Range(sheet.Id, 2, 1, 4, 2));

        var result = session.ExecuteQuickAnalysisTotal(Operation(session, "total.sum"));

        result.Failure.Should().Be(QuickAnalysisWorkbookOperationFailure.InvalidOperation);
        sheet.GetCell(new CellAddress(sheet.Id, 2, 3))!.Value.Should().Be(new NumberValue(6));
        session.CanUndo.Should().BeFalse();
    }

    [Fact]
    public void ExecuteQuickAnalysisTotal_OwnsCommandSelectionAndUndoState()
    {
        using var session = new WorkbookSessionFactory().CreateNew(240, 320);
        var sheet = session.ActiveSheet;
        var range = Range(sheet.Id, 1, 1, 3, 2);
        SeedNumericRange(sheet, range);
        session.SelectRange(range);

        var result = session.ExecuteQuickAnalysisTotal(Operation(session, "total.sum"));

        result.Success.Should().BeTrue(result.ErrorMessage);
        result.AppliedItemCount.Should().Be(3);
        result.SelectedCell.Should().Be(new CellAddress(sheet.Id, 3, 3));
        result.SelectedCell.Should().Be(session.ActiveCell);
        sheet.GetCell(new CellAddress(sheet.Id, 1, 3))!.FormulaText.Should().Be("SUM(A1:B1)");
        sheet.GetCell(new CellAddress(sheet.Id, 3, 3))!.FormulaText.Should().Be("SUM(A3:B3)");
        session.CanUndo.Should().BeTrue();

        session.UndoLastEdit().Success.Should().BeTrue();
        sheet.GetCell(new CellAddress(sheet.Id, 1, 3)).Should().BeNull();
        sheet.GetCell(new CellAddress(sheet.Id, 3, 3)).Should().BeNull();
    }

    [Theory]
    [InlineData("total.sum.row", "SUM")]
    [InlineData("total.average.row", "AVERAGE")]
    public void ExecuteQuickAnalysisTotal_ColumnTotalsApplyBelowEveryArea(string itemId, string function)
    {
        using var session = new WorkbookSessionFactory().CreateNew(240, 320);
        var sheet = session.ActiveSheet;
        var first = Range(sheet.Id, 1, 1, 2, 2);
        var second = Range(sheet.Id, 5, 5, 6, 6);
        SeedNumericRange(sheet, first);
        SeedNumericRange(sheet, second);
        session.SelectRanges(second, [second, first]);

        var result = session.ExecuteQuickAnalysisTotal(Operation(session, itemId));

        result.Success.Should().BeTrue(result.ErrorMessage);
        result.AppliedItemCount.Should().Be(4);
        session.ActiveCell.Should().Be(new CellAddress(sheet.Id, 7, 6));
        sheet.GetCell(new CellAddress(sheet.Id, 3, 1))!.FormulaText.Should().Be($"{function}(A1:A2)");
        sheet.GetCell(new CellAddress(sheet.Id, 7, 6))!.FormulaText.Should().Be($"{function}(F5:F6)");
        session.UndoLastEdit().Success.Should().BeTrue();
        sheet.GetCell(new CellAddress(sheet.Id, 3, 1)).Should().BeNull();
        sheet.GetCell(new CellAddress(sheet.Id, 7, 6)).Should().BeNull();
        session.CanUndo.Should().BeFalse();
    }

    [Fact]
    public void ExecuteQuickAnalysisTotal_RejectsColumnDestinationInsideAnotherArea()
    {
        using var session = new WorkbookSessionFactory().CreateNew(240, 320);
        var sheet = session.ActiveSheet;
        var first = Range(sheet.Id, 1, 1, 2, 2);
        var second = Range(sheet.Id, 3, 2, 4, 3);
        SeedNumericRange(sheet, first);
        SeedNumericRange(sheet, second);
        session.SelectRanges(first, [first, second]);

        var result = session.ExecuteQuickAnalysisTotal(Operation(session, "total.sum.row"));

        result.Failure.Should().Be(QuickAnalysisWorkbookOperationFailure.InvalidOperation);
        sheet.GetCell(new CellAddress(sheet.Id, 3, 1)).Should().BeNull();
        session.CanUndo.Should().BeFalse();
    }

    [Fact]
    public void ExecuteQuickAnalysisTotal_AppliesToEveryAreaInOneUndo()
    {
        using var session = new WorkbookSessionFactory().CreateNew(240, 320);
        var sheet = session.ActiveSheet;
        var first = Range(sheet.Id, 1, 1, 2, 2);
        var second = Range(sheet.Id, 5, 5, 6, 6);
        SeedNumericRange(sheet, first);
        SeedNumericRange(sheet, second);
        session.SelectRanges(second, [second, first]);

        var result = session.ExecuteQuickAnalysisTotal(Operation(session, "total.sum"));

        result.Success.Should().BeTrue(result.ErrorMessage);
        result.AppliedItemCount.Should().Be(4);
        sheet.GetCell(new CellAddress(sheet.Id, 2, 3))!.FormulaText.Should().Be("SUM(A2:B2)");
        sheet.GetCell(new CellAddress(sheet.Id, 6, 7))!.FormulaText.Should().Be("SUM(E6:F6)");
        session.ActiveCell.Should().Be(new CellAddress(sheet.Id, 6, 7));
        session.UndoLastEdit().Success.Should().BeTrue();
        sheet.GetCell(new CellAddress(sheet.Id, 2, 3)).Should().BeNull();
        sheet.GetCell(new CellAddress(sheet.Id, 6, 7)).Should().BeNull();
        session.CanUndo.Should().BeFalse();
    }

    [Fact]
    public void ExecuteQuickAnalysisTotal_RejectsDestinationInsideAnotherAreaWithoutEditing()
    {
        using var session = new WorkbookSessionFactory().CreateNew(240, 320);
        var sheet = session.ActiveSheet;
        var first = Range(sheet.Id, 1, 1, 2, 2);
        var second = Range(sheet.Id, 2, 3, 3, 4);
        SeedNumericRange(sheet, first);
        SeedNumericRange(sheet, second);
        session.SelectRanges(first, [first, second]);

        var result = session.ExecuteQuickAnalysisTotal(Operation(session, "total.sum"));

        result.Success.Should().BeFalse();
        result.Failure.Should().Be(QuickAnalysisWorkbookOperationFailure.InvalidOperation);
        sheet.GetCell(new CellAddress(sheet.Id, 1, 3)).Should().BeNull();
        sheet.GetCell(new CellAddress(sheet.Id, 2, 3))!.Value.Should().Be(new NumberValue(6));
        session.CanUndo.Should().BeFalse();
    }

    [Fact]
    public void ExecuteQuickAnalysisSparklines_OwnsHeaderDetectionAndCommandSequence()
    {
        using var session = new WorkbookSessionFactory().CreateNew(240, 320);
        var sheet = session.ActiveSheet;
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Q1"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Q2"));
        var range = Range(sheet.Id, 1, 1, 3, 2);
        for (uint row = 2; row <= 3; row++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), new NumberValue(row));
            sheet.SetCell(new CellAddress(sheet.Id, row, 2), new NumberValue(row * 10));
        }
        session.SelectRange(range);

        var result = session.ExecuteQuickAnalysisSparklines(Operation(session, "sparkline.line"));

        result.Success.Should().BeTrue(result.ErrorMessage);
        result.AppliedItemCount.Should().Be(2);
        result.SourceRange.Should().Be(range);
        sheet.Sparklines.Select(sparkline => sparkline.Location).Should().Equal(
            new CellAddress(sheet.Id, 2, 3),
            new CellAddress(sheet.Id, 3, 3));
        sheet.Sparklines.Should().OnlyContain(sparkline => sparkline.Kind == SparklineKind.Line);
    }

    [Fact]
    public void ExecuteQuickAnalysisSparklines_AppliesToEveryAreaWithSeparateGroupsAndOneUndo()
    {
        using var session = new WorkbookSessionFactory().CreateNew(240, 320);
        var sheet = session.ActiveSheet;
        var first = Range(sheet.Id, 1, 1, 3, 2);
        var second = Range(sheet.Id, 5, 5, 7, 6);
        SeedNumericRange(sheet, first);
        SeedNumericRange(sheet, second);
        session.SelectRanges(first, [first, second]);

        var result = session.ExecuteQuickAnalysisSparklines(Operation(session, "sparkline.line"));

        result.Success.Should().BeTrue(result.ErrorMessage);
        result.AppliedItemCount.Should().Be(6);
        var firstGroup = sheet.Sparklines.Where(item => item.Location.Col == 3).ToArray();
        var secondGroup = sheet.Sparklines.Where(item => item.Location.Col == 7).ToArray();
        firstGroup.Should().HaveCount(3);
        secondGroup.Should().HaveCount(3);
        firstGroup.Select(item => item.GroupId).Distinct().Should().ContainSingle();
        secondGroup.Select(item => item.GroupId).Distinct().Should().ContainSingle();
        firstGroup[0].GroupId.Should().NotBe(secondGroup[0].GroupId);
        session.UndoLastEdit().Success.Should().BeTrue();
        sheet.Sparklines.Should().BeEmpty();
    }

    [Fact]
    public void ExecuteQuickAnalysisSparklines_ReplacesLocationsAndRestoresPreviousGroupsOnUndo()
    {
        using var session = new WorkbookSessionFactory().CreateNew(240, 320);
        var sheet = session.ActiveSheet;
        var range = Range(sheet.Id, 1, 1, 3, 2);
        SeedNumericRange(sheet, range);
        session.SelectRange(range);
        session.ExecuteQuickAnalysisSparklines(Operation(session, "sparkline.line")).Success.Should().BeTrue();
        var original = sheet.Sparklines.ToArray();
        original.Should().HaveCount(3);

        session.SelectRange(range);
        session.ExecuteQuickAnalysisSparklines(Operation(session, "sparkline.column")).Success.Should().BeTrue();
        sheet.Sparklines.Should().HaveCount(3);
        sheet.Sparklines.Should().OnlyContain(item => item.Kind == SparklineKind.Column);
        session.UndoLastEdit().Success.Should().BeTrue();
        sheet.Sparklines.Should().Equal(original);
        session.RedoLastEdit().Success.Should().BeTrue();
        sheet.Sparklines.Should().HaveCount(3);
        sheet.Sparklines.Should().OnlyContain(item => item.Kind == SparklineKind.Column);
    }

    [Fact]
    public void ExecuteQuickAnalysisSparklines_RejectsOverlapWithoutEditing()
    {
        using var session = new WorkbookSessionFactory().CreateNew(240, 320);
        var sheet = session.ActiveSheet;
        var first = Range(sheet.Id, 1, 1, 2, 2);
        var second = Range(sheet.Id, 2, 3, 3, 4);
        SeedNumericRange(sheet, first);
        SeedNumericRange(sheet, second);
        session.SelectRanges(first, [first, second]);

        var result = session.ExecuteQuickAnalysisSparklines(Operation(session, "sparkline.line"));

        result.Success.Should().BeFalse();
        sheet.Sparklines.Should().BeEmpty();
        session.CanUndo.Should().BeFalse();
    }

    [Fact]
    public void ExecuteQuickAnalysisSparklines_GroupsAllInsertsIntoOneUndoEntry()
    {
        using var session = new WorkbookSessionFactory().CreateNew(240, 320);
        var sheet = session.ActiveSheet;
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Q1"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Q2"));
        var range = Range(sheet.Id, 1, 1, 5, 2);
        for (uint row = 2; row <= 5; row++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), new NumberValue(row));
            sheet.SetCell(new CellAddress(sheet.Id, row, 2), new NumberValue(row * 10));
        }
        session.SelectRange(range);

        var result = session.ExecuteQuickAnalysisSparklines(Operation(session, "sparkline.line"));

        result.Success.Should().BeTrue(result.ErrorMessage);
        result.AppliedItemCount.Should().Be(4);
        sheet.Sparklines.Should().HaveCount(4);

        // The whole Quick Analysis operation must land as a single undo entry, not one per
        // inserted sparkline -- R165-services-quickanalysis-sparklines-undo-1.
        session.CanUndo.Should().BeTrue();
        session.GetUndoHistory(10).Should().ContainSingle()
            .Which.Label.Should().Be("Quick Analysis Sparklines");

        session.UndoLastEdit().Success.Should().BeTrue();
        sheet.Sparklines.Should().BeEmpty();
        session.CanUndo.Should().BeFalse();
    }

    [Fact]
    public void SelectFormulaPointModeSourceRange_OwnsSheetAndRangeTransition()
    {
        using var session = new WorkbookSessionFactory().CreateNew(240, 320);
        var sourceSheet = session.ActiveSheet;
        var pointedSheet = session.Workbook.AddSheet("Pointed");
        var pointed = Range(pointedSheet.Id, 2, 3, 4, 5);

        session.SelectFormulaPointModeSourceRange(pointed).Should().BeTrue();

        session.ActiveSheet.Should().BeSameAs(pointedSheet);
        session.SelectedRange.Should().Be(pointed);
        session.ActiveCell.Should().Be(pointed.Start);

        session.SelectFormulaPointModeSourceRange(
                Range(SheetId.New(), 1, 1, 1, 1))
            .Should()
            .BeFalse();
        session.ActiveSheet.Should().BeSameAs(pointedSheet);
        sourceSheet.Should().NotBeSameAs(session.ActiveSheet);
    }

    private static QuickAnalysisHostOperation Operation(WorkbookSession session, string itemId)
    {
        var plan = new QuickAnalysisShellSession().PlanOpen(
            session.ActiveSheet,
            session.SelectedRange,
            QuickAnalysisShellCapabilities.DialogBacked);
        var item = plan.ShellPlan.AllItems().Single(candidate => candidate.Id == itemId);
        return QuickAnalysisHostOperationPlanner.Plan(item);
    }

    private static void SeedNumericRange(Sheet sheet, GridRange range)
    {
        for (var row = range.Start.Row; row <= range.End.Row; row++)
        {
            for (var col = range.Start.Col; col <= range.End.Col; col++)
                sheet.SetCell(new CellAddress(sheet.Id, row, col), new NumberValue(row * col));
        }
    }

    private static GridRange Range(
        SheetId sheetId,
        uint startRow,
        uint startCol,
        uint endRow,
        uint endCol) =>
        new(
            new CellAddress(sheetId, startRow, startCol),
            new CellAddress(sheetId, endRow, endCol));
}
