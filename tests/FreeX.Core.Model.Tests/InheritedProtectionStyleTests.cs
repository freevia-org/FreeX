using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

public class InheritedProtectionStyleTests
{
    [Fact]
    public void ProtectedCells_UseInheritedStylesForEditingAndSelection()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var unlocked = workbook.RegisterStyle(new CellStyle { Locked = false });
        var locked = workbook.RegisterStyle(new CellStyle { Locked = true, Bold = true });
        sheet.RowStyles[2] = unlocked;
        sheet.ColumnStyles[3] = unlocked;
        var rowCell = new CellAddress(sheet.Id, 2, 1);
        var columnCell = new CellAddress(sheet.Id, 1, 3);
        var explicitCell = new CellAddress(sheet.Id, 2, 3);
        var emptyCell = new CellAddress(sheet.Id, 2, 4);
        sheet.SetCell(rowCell, new TextValue("row"));
        sheet.SetCell(columnCell, new TextValue("column"));
        var cell = Cell.FromValue(new TextValue("locked"));
        cell.StyleId = locked;
        sheet.SetCell(explicitCell, cell);
        sheet.IsProtected = true;
        sheet.ProtectionPermissions.Clear();
        sheet.ProtectionPermissions.Add(SheetProtectionPermission.SelectUnlockedCells);

        foreach (var address in new[] { rowCell, columnCell, emptyCell })
        {
            CommandGuards.CanEditCell(workbook, sheet, address).Should().BeTrue();
            CommandGuards.CanSelectCell(workbook, sheet, address).Should().BeTrue();
        }
        CommandGuards.CanEditCell(workbook, sheet, explicitCell).Should().BeFalse();
        CommandGuards.CanSelectCell(workbook, sheet, explicitCell).Should().BeFalse();

        var context = new TestCommandContext(workbook);
        var edit = EditCellsCommand.ForValue(sheet.Id, rowCell, new TextValue("updated"));
        edit.Apply(context).Success.Should().BeTrue();
        sheet.GetValue(rowCell).Should().Be(new TextValue("updated"));
        CommandGuards.CanEditCell(workbook, sheet, rowCell).Should().BeTrue();
        edit.Revert(context);
        sheet.GetValue(rowCell).Should().Be(new TextValue("row"));
        CommandGuards.CanEditCell(workbook, sheet, rowCell).Should().BeTrue();
        EditCellsCommand.ForValue(sheet.Id, explicitCell, new TextValue("blocked"))
            .Apply(context).Success.Should().BeFalse();
    }

    [Fact]
    public void FormulaAudit_UsesInheritedLockState()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var unlocked = workbook.RegisterStyle(new CellStyle { Locked = false });
        var locked = workbook.RegisterStyle(new CellStyle { Locked = true, Bold = true });
        sheet.RowStyles[2] = unlocked;
        sheet.ColumnStyles[3] = unlocked;
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), Cell.FromFormula("1+1"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 3), Cell.FromFormula("1+1"));
        var explicitCell = Cell.FromFormula("1+1");
        explicitCell.StyleId = locked;
        sheet.SetCell(new CellAddress(sheet.Id, 2, 3), explicitCell);

        FormulaAuditingService.FindFormulaErrorIssues(workbook, sheet.Id)
            .Where(issue => issue.ErrorCode == FormulaAuditingService.UnlockedFormulaCellsErrorCode)
            .Select(issue => issue.Cell).Should().BeEquivalentTo("A2", "C1");
    }

    [Fact]
    public void FlashFill_PreservesInheritedAndCellStylesThroughUndo()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var textStyle = workbook.RegisterStyle(new CellStyle { NumberFormat = "@", Bold = true });
        sheet.ColumnStyles[2] = textStyle;
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("John Smith"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("Jane Doe"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("John"));
        var target = new CellAddress(sheet.Id, 2, 2);
        var context = new TestCommandContext(workbook);
        var command = new FlashFillCommand(sheet.Id, 2, 1, 1, 2);

        command.Apply(context).Success.Should().BeTrue();
        sheet.GetValue(target).Should().Be(new TextValue("Jane"));
        sheet.GetEffectiveStyleId(2, 2).Should().Be(textStyle);
        command.Revert(context);
        sheet.GetCell(target).Should().BeNull();
        sheet.GetEffectiveStyleId(2, 2).Should().Be(textStyle);
    }
}
