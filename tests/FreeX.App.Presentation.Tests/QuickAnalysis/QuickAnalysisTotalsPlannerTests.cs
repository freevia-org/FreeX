using FluentAssertions;
using FreeX.App.Presentation.QuickAnalysis;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.QuickAnalysis;

public sealed class QuickAnalysisTotalsPlannerTests
{
    [Fact]
    public void BuildPercentTotalEdits_CreatesAdjacentPercentOfSelectionFormulas()
    {
        var sheetId = SheetId.New();
        var range = new GridRange(new CellAddress(sheetId, 2, 2), new CellAddress(sheetId, 4, 4));

        var edits = QuickAnalysisTotalsPlanner.BuildPercentTotalEdits(range);

        edits.Select(edit => edit.Address).Should().Equal(
            new CellAddress(sheetId, 2, 5),
            new CellAddress(sheetId, 3, 5),
            new CellAddress(sheetId, 4, 5));
        edits[0].NewCell.FormulaText.Should().Be("SUM(B2:D2)/SUM($B$2:$D$4)");
        edits[2].NewCell.FormulaText.Should().Be("SUM(B4:D4)/SUM($B$2:$D$4)");
    }

    [Theory]
    [InlineData("SUM", "SUM(B2:D2)", "SUM(B4:D4)")]
    [InlineData("AVERAGE", "AVERAGE(B2:D2)", "AVERAGE(B4:D4)")]
    [InlineData("COUNT", "COUNT(B2:D2)", "COUNT(B4:D4)")]
    [InlineData("MAX", "MAX(B2:D2)", "MAX(B4:D4)")]
    [InlineData("MIN", "MIN(B2:D2)", "MIN(B4:D4)")]
    public void BuildAggregateEdits_CreatesAdjacentRowAggregateFormulas(
        string functionName,
        string firstFormula,
        string lastFormula)
    {
        var sheetId = SheetId.New();
        var range = new GridRange(new CellAddress(sheetId, 2, 2), new CellAddress(sheetId, 4, 4));

        var edits = QuickAnalysisTotalsPlanner.BuildAggregateEdits(range, functionName);

        edits.Select(edit => edit.Address).Should().Equal(
            new CellAddress(sheetId, 2, 5),
            new CellAddress(sheetId, 3, 5),
            new CellAddress(sheetId, 4, 5));
        edits[0].NewCell.FormulaText.Should().Be(firstFormula);
        edits[2].NewCell.FormulaText.Should().Be(lastFormula);
    }

    [Fact]
    public void BuildRunningTotalEdits_CreatesAdjacentCumulativeSelectionFormulas()
    {
        var sheetId = SheetId.New();
        var range = new GridRange(new CellAddress(sheetId, 2, 2), new CellAddress(sheetId, 4, 4));

        var edits = QuickAnalysisTotalsPlanner.BuildRunningTotalEdits(range);

        edits.Select(edit => edit.Address).Should().Equal(
            new CellAddress(sheetId, 2, 5),
            new CellAddress(sheetId, 3, 5),
            new CellAddress(sheetId, 4, 5));
        edits[0].NewCell.FormulaText.Should().Be("SUM($B$2:$D$2)");
        edits[2].NewCell.FormulaText.Should().Be("SUM($B$2:$D$4)");
    }

    [Fact]
    public void BuildAggregateEdits_ReturnsNoEditsWhenAdjacentColumnIsOutsideSheet()
    {
        var sheetId = SheetId.New();
        var range = new GridRange(
            new CellAddress(sheetId, 2, CellAddress.MaxCol),
            new CellAddress(sheetId, 4, CellAddress.MaxCol));

        QuickAnalysisTotalsPlanner.BuildAggregateEdits(range, "SUM").Should().BeEmpty();
    }
    [Theory]
    [InlineData("SUM")]
    [InlineData("AVERAGE")]
    public void BuildAggregateEdits_RowOutputPlacesColumnTotalsBelowSelection(string function)
    {
        var sheet = SheetId.New();
        var range = new GridRange(new CellAddress(sheet, 2, 2), new CellAddress(sheet, 4, 4));
        var edits = QuickAnalysisTotalsPlanner.BuildAggregateEdits(range, function, QuickAnalysisTotalOrientation.Row);
        edits.Select(edit => edit.Address).Should().Equal(
            new CellAddress(sheet, 5, 2), new CellAddress(sheet, 5, 3), new CellAddress(sheet, 5, 4));
        edits.Select(edit => edit.NewCell.FormulaText).Should().Equal(
            $"{function}(B2:B4)", $"{function}(C2:C4)", $"{function}(D2:D4)");
        var edge = new GridRange(new CellAddress(sheet, CellAddress.MaxRow, 1),
            new CellAddress(sheet, CellAddress.MaxRow, 2));
        QuickAnalysisTotalsPlanner.BuildAggregateEdits(edge, function, QuickAnalysisTotalOrientation.Row).Should().BeEmpty();
    }

    [Fact]
    public void ColumnTotalSuggestion_PreservesOrientationThroughRouteAndPreview()
    {
        var sheet = SheetId.New();
        var range = new GridRange(new CellAddress(sheet, 2, 2), new CellAddress(sheet, 4, 4));
        var model = QuickAnalysisModelBuilder.BuildDisplayModel(new QuickAnalysisSelectionDescription(
            range, false, [QuickAnalysisColumnKind.Numeric, QuickAnalysisColumnKind.Numeric, QuickAnalysisColumnKind.Numeric]));
        var item = model.AllItems().Single(candidate => candidate.Id == "total.sum.row");
        item.Route.TotalOrientation.Should().Be(QuickAnalysisTotalOrientation.Row);
        QuickAnalysisPlanner.BuildHoverPreview(range, item).Range.Should().Be(
            new GridRange(new CellAddress(sheet, 5, 2), new CellAddress(sheet, 5, 4)));
        var shell = QuickAnalysisShellPlanner.BuildMenuPlan(model, QuickAnalysisShellCapabilities.DialogBacked, range);
        var operation = QuickAnalysisHostOperationPlanner.Plan(shell.AllItems().Single(candidate => candidate.Id == item.Id));
        QuickAnalysisHostOperationPlanner.TryBuildTotalFormulaEdits(operation, range, out var edits).Should().BeTrue();
        edits[0].NewCell.FormulaText.Should().Be("SUM(B2:B4)");
    }

}
