using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

/// <summary>Excel's Fill Down (Ctrl+D) fills only the visible cells of a filtered range.</summary>
public sealed class FillDownFilteredRowsTests
{
    [Fact]
    public void FillDown_SkipsRowsHiddenByAFilter_AndUndoRestores()
    {
        var workbook = new Workbook("fill");
        var sheet = workbook.AddSheet("Sheet1");
        string[] items = ["Item", "Pear", "Apple", "Pear", "Fig", "Pear"];
        for (uint row = 1; row <= 6; row++)
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), new TextValue(items[row - 1]));
        sheet.AutoFilter = new WorksheetAutoFilterModel("A1:A6", null);
        var ctx = new TestCommandContext(workbook);
        new FilterCommand(sheet.Id, GridRange.Parse("A1:A6", sheet.Id), 0, ["Pear"]).Apply(ctx).Success.Should().BeTrue();
        sheet.SetCell(new CellAddress(sheet.Id, 2, 3), new TextValue("ok"));

        var fill = new FillCellsCommand(sheet.Id, GridRange.Parse("C2:C6", sheet.Id), FillCellsDirection.Down);
        fill.Apply(ctx).Success.Should().BeTrue();

        sheet.GetValue(4, 3).Should().Be(new TextValue("ok"));
        sheet.GetValue(6, 3).Should().Be(new TextValue("ok"));
        sheet.GetCell(3, 3).Should().BeNull("row 3 is hidden by the filter");
        sheet.GetCell(5, 3).Should().BeNull("row 5 is hidden by the filter");

        fill.Revert(ctx);
        sheet.GetCell(4, 3).Should().BeNull();
        sheet.GetCell(6, 3).Should().BeNull();
    }

    [Fact]
    public void FillDown_StillFillsManuallyHiddenRows_WhenNoFilterIsActive()
    {
        var workbook = new Workbook("fill");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("x"));
        sheet.HiddenRows.Add(2);

        new FillCellsCommand(sheet.Id, GridRange.Parse("A1:A3", sheet.Id), FillCellsDirection.Down)
            .Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();

        sheet.GetValue(2, 1).Should().Be(new TextValue("x"));
        sheet.GetValue(3, 1).Should().Be(new TextValue("x"));
    }

    private sealed class TestCommandContext(Workbook workbook) : ICommandContext
    {
        public Workbook Workbook { get; } = workbook;

        public Sheet GetSheet(SheetId sheetId) =>
            Workbook.GetSheet(sheetId) ?? throw new KeyNotFoundException($"Sheet {sheetId} not found");
    }
}
