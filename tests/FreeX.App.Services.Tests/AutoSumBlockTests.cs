using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

public sealed class AutoSumBlockTests
{
    [Theory]
    [InlineData("SUM", false)]
    [InlineData("AVERAGE", false)]
    [InlineData("SUM", true)]
    [InlineData("COUNTA", true)]
    public void RectangularTotalsAreWrittenPerLineAndUndoTogether(string function, bool horizontal)
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        using var session = new WorkbookSessionFactory().Create(
            new StartupWorkbookLoadResult(workbook, "Book.fxl", "Opened .fxl.", IsFallback: false),
            viewportHeight: 240, viewportWidth: 320);
        var selection = GridRange.Parse(horizontal ? "A1:D3" : "A1:C4", sheet.Id);
        for (uint row = 1; row <= 3; row++)
        for (uint col = 1; col <= 3; col++)
            sheet.SetCell(new CellAddress(sheet.Id, row, col),
                function == "COUNTA" ? new TextValue("Item") : new NumberValue(row * 10 + col));
        session.SelectRange(selection);

        var result = session.InsertAutoSumFormula(function);
        result.Success.Should().BeTrue(result.ErrorMessage);
        for (uint i = 1; i <= 3; i++)
        {
            var target = new CellAddress(sheet.Id, horizontal ? i : 4, horizontal ? 4 : i);
            var expected = horizontal
                ? $"{function}(A{i}:C{i})"
                : $"{function}({CellAddress.NumberToColumnName(i)}1:{CellAddress.NumberToColumnName(i)}3)";
            sheet.GetCell(target)!.FormulaText.Should().Be(expected);
        }

        session.UndoLastEdit().Success.Should().BeTrue();
        for (uint i = 1; i <= 3; i++)
            sheet.GetCell(new CellAddress(sheet.Id, horizontal ? i : 4, horizontal ? 4 : i)).Should().BeNull();
        session.RedoLastEdit().Success.Should().BeTrue();
        sheet.GetCell(new CellAddress(sheet.Id, horizontal ? 1u : 4u, horizontal ? 4u : 1u))!.FormulaText.Should().NotBeNull();
    }

    [Fact]
    public void ValidationOnOneTotalRejectsTheEntireBlock()
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        using var session = new WorkbookSessionFactory().Create(
            new StartupWorkbookLoadResult(workbook, "Book.fxl", "Opened .fxl.", IsFallback: false),
            viewportHeight: 240, viewportWidth: 320);
        for (uint row = 1; row <= 2; row++)
        for (uint col = 1; col <= 2; col++)
            sheet.SetCell(new CellAddress(sheet.Id, row, col), new NumberValue(10));
        var blocked = new CellAddress(sheet.Id, 3, 2);
        sheet.DataValidations.Add(new DataValidation
        {
            AppliesTo = new GridRange(blocked, blocked), Type = DvType.WholeNumber,
            Operator = DvOperator.LessThanOrEqual, Formula1 = "5",
            AlertStyle = DvAlertStyle.Stop, ShowErrorMessage = true
        });
        session.SelectRange(GridRange.Parse("A1:B3", sheet.Id));

        var result = session.InsertAutoSumFormula("SUM");

        result.Success.Should().BeFalse();
        sheet.GetCell(new CellAddress(sheet.Id, 3, 1)).Should().BeNull();
        sheet.GetCell(blocked).Should().BeNull();
        session.CanUndo.Should().BeFalse();
    }

    [Fact]
    public void PopulatedTrailingCellsAreNotOverwritten()
    {
        var sheet = new Sheet(SheetId.New(), "Sheet1");
        var selection = GridRange.Parse("A1:C3", sheet.Id);
        foreach (var address in selection.AllCells())
            sheet.SetCell(address, new NumberValue(1));
        AutoSumFormulaPlanner.TryCreatePlans(sheet, "SUM", selection, out var plans).Should().BeTrue();
        plans.Should().HaveCount(3);
        plans.Should().OnlyContain(plan => plan.Target.Row == 4);
        plans.Select(plan => plan.Formula).Should().Equal("SUM(A1:A3)", "SUM(B1:B3)", "SUM(C1:C3)");
    }
}
