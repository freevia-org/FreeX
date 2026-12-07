using FluentAssertions;
using FreeX.Core.Calc.AnalysisToolPak;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

public sealed class AnalysisToolOutputCommandTests
{
    private static AnalysisOutputGrid SampleGrid()
    {
        var grid = new AnalysisOutputGrid();
        grid.Text(0, 0, "Bin");
        grid.Text(0, 1, "Frequency");
        grid.Number(1, 0, 5);
        grid.Number(1, 1, 0.25, "0.00%");
        grid.Set(2, 0, AnalysisOutputCell.FromFormula("AVERAGE(A1:A2)"));
        grid.Set(2, 1, AnalysisOutputCell.NotAvailable);
        return grid;
    }

    [Fact]
    public void OutputRange_WritesTableAndUndoRestoresPreviousCells()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Data");
        var ctx = new TestCommandContext(workbook);
        sheet.SetCell(new CellAddress(sheet.Id, 4, 4), new TextValue("old"));
        var command = new AnalysisToolOutputCommand("Histogram", SampleGrid(), new CellAddress(sheet.Id, 3, 3));

        var outcome = command.Apply(ctx);

        outcome.Success.Should().BeTrue();
        outcome.AffectedCells.Should().HaveCount(6);
        command.OutputRange.Should().Be(GridRange.Parse("C3:D5", sheet.Id));
        sheet.GetValue(3, 3).Should().Be(new TextValue("Bin"));
        sheet.GetValue(4, 4).Should().Be(new NumberValue(0.25));
        workbook.GetStyle(sheet.GetCell(new CellAddress(sheet.Id, 4, 4))!.StyleId).NumberFormat.Should().Be("0.00%");
        sheet.GetCell(new CellAddress(sheet.Id, 5, 3))!.FormulaText.Should().Be("AVERAGE(A1:A2)");
        sheet.GetValue(5, 4).Should().Be(ErrorValue.NA);

        command.Revert(ctx);

        sheet.GetValue(4, 4).Should().Be(new TextValue("old"));
        sheet.GetCell(new CellAddress(sheet.Id, 3, 3)).Should().BeNull();
        sheet.GetCell(new CellAddress(sheet.Id, 5, 3)).Should().BeNull();
    }

    [Fact]
    public void OutputRange_RerunWithSameOutputIsNoOp()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Data");
        var ctx = new TestCommandContext(workbook);
        new AnalysisToolOutputCommand("Histogram", SampleGrid(), new CellAddress(sheet.Id, 1, 1)).Apply(ctx).Success.Should().BeTrue();

        var again = new AnalysisToolOutputCommand("Histogram", SampleGrid(), new CellAddress(sheet.Id, 1, 1)).Apply(ctx);

        again.Success.Should().BeTrue();
        again.IsNoOp.Should().BeTrue();
    }

    [Fact]
    public void NewWorksheet_InsertsBeforeActiveSheetAndRedoKeepsSheetId()
    {
        var workbook = new Workbook("test");
        var first = workbook.AddSheet("First");
        var data = workbook.AddSheet("Data");
        var ctx = new TestCommandContext(workbook);
        var command = new AnalysisToolOutputCommand("Histogram", SampleGrid(), data.Id, "Results");

        command.Apply(ctx).Success.Should().BeTrue();

        workbook.Sheets.Select(s => s.Name).Should().Equal("First", "Results", "Data");
        var resultsId = command.OutputSheetId!.Value;
        workbook.GetSheet(resultsId)!.GetValue(1, 2).Should().Be(new TextValue("Frequency"));

        command.Revert(ctx);
        workbook.Sheets.Select(s => s.Name).Should().Equal("First", "Data");

        command.Apply(ctx).Success.Should().BeTrue();
        command.OutputSheetId.Should().Be(resultsId);
        first.Name.Should().Be("First");
    }

    [Fact]
    public void NewWorksheet_DefaultsToFirstFreeSheetName()
    {
        var workbook = new Workbook("test");
        var data = workbook.AddSheet("Sheet1");
        var command = new AnalysisToolOutputCommand("Regression", SampleGrid(), data.Id, null);

        command.Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();

        workbook.GetSheet(command.OutputSheetId!.Value)!.Name.Should().Be("Sheet2");
    }

    [Fact]
    public void ProtectedSheetAndDuplicateNameAreRejectedWithoutChanges()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Data");
        sheet.IsProtected = true;
        var ctx = new TestCommandContext(workbook);

        new AnalysisToolOutputCommand("Sampling", SampleGrid(), new CellAddress(sheet.Id, 1, 1)).Apply(ctx).Success.Should().BeFalse();
        sheet.GetCell(new CellAddress(sheet.Id, 1, 1)).Should().BeNull();

        new AnalysisToolOutputCommand("Sampling", SampleGrid(), sheet.Id, "Data").Apply(ctx).Success.Should().BeFalse();
        workbook.SheetCount.Should().Be(1);
    }
}
