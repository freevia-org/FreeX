using FluentAssertions;
using FreeX.App.Presentation.QuickAnalysis;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.QuickAnalysis;

public sealed class QuickAnalysisSelectionAffordancePlannerTests
{
    [Fact]
    public void Plan_ShowsForMultiCellSelectionOverWorksheetContent()
    {
        var sheet = new Workbook("Book").AddSheet("Data");
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new TextValue("Name"));

        var selection = new GridRange(
            new CellAddress(sheet.Id, 1, 1),
            new CellAddress(sheet.Id, 3, 3));

        QuickAnalysisSelectionAffordancePlanner.Plan(sheet, selection).Should().Be(selection);
    }

    [Fact]
    public void Plan_HidesForSelectionsThatCannotOpenQuickAnalysis()
    {
        var sheet = new Workbook("Book").AddSheet("Data");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(1));
        var singleCell = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 1, 1));
        var wholeColumn = new GridRange(
            new CellAddress(sheet.Id, 1, 1),
            new CellAddress(sheet.Id, CellAddress.MaxRow, 1));
        var outsideContent = new GridRange(
            new CellAddress(sheet.Id, 4, 4),
            new CellAddress(sheet.Id, 5, 5));

        QuickAnalysisSelectionAffordancePlanner.Plan(sheet, null).Should().BeNull();
        QuickAnalysisSelectionAffordancePlanner.Plan(sheet, singleCell).Should().BeNull();
        QuickAnalysisSelectionAffordancePlanner.Plan(sheet, wholeColumn).Should().BeNull();
        QuickAnalysisSelectionAffordancePlanner.Plan(sheet, outsideContent).Should().BeNull();
    }
}
