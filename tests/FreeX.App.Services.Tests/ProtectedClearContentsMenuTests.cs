using FluentAssertions;
using FreeX.App.Services.Ribbon;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

public sealed class ProtectedClearContentsMenuTests
{
    [Theory]
    [InlineData(WorksheetContextMenuTargetKind.Worksheet)]
    [InlineData(WorksheetContextMenuTargetKind.RowSelection)]
    [InlineData(WorksheetContextMenuTargetKind.ColumnSelection)]
    public void ProtectedMenu_AllowsClearContentsOnlyForEditableSelection(WorksheetContextMenuTargetKind target)
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet1");
        var unlocked = new CellAddress(sheet.Id, 1, 1);
        var locked = new CellAddress(sheet.Id, 1, 2);
        var style = workbook.RegisterStyle(new CellStyle { Locked = false });
        sheet.SetCell(unlocked, new TextValue("editable"));
        sheet.SetCell(locked, new TextValue("locked"));
        sheet.SetStyleOnly(unlocked.Row, unlocked.Col, style);
        sheet.IsProtected = true;

        bool CanClear(params GridRange[] selections)
        {
            var state = WorksheetContextMenuPlanner.ResolveWorksheetState(workbook, sheet, unlocked, selections);
            var commands = WorksheetContextMenuPlanner.BuildCommands(target, state);
            return Flatten(commands).Single(command => command.Action == WorksheetContextMenuAction.ClearContents).IsEnabled;
        }

        CanClear(new GridRange(unlocked, unlocked)).Should().BeTrue();
        CanClear(new GridRange(locked, locked)).Should().BeFalse();
        CanClear(new GridRange(unlocked, locked)).Should().BeFalse();
        CanClear(new GridRange(unlocked, unlocked), new GridRange(locked, locked)).Should().BeFalse();
    }

    [Fact]
    public void ProtectedMenu_RecognizesUnlockedAllowEditRangesAndKeepsFormattingProtected()
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet1");
        var address = new CellAddress(sheet.Id, 2, 2);
        var range = new GridRange(address, address);
        sheet.AllowEditRanges.Add(range);
        sheet.SetCell(address, new TextValue("editable"));
        sheet.IsProtected = true;

        var state = WorksheetContextMenuPlanner.ResolveWorksheetState(workbook, sheet, address, [range]);
        var commands = Flatten(WorksheetContextMenuPlanner.BuildCommands(WorksheetContextMenuTargetKind.Worksheet, state)).ToArray();
        commands.Single(command => command.Action == WorksheetContextMenuAction.ClearContents).IsEnabled.Should().BeTrue();
        commands.Single(command => command.Action == WorksheetContextMenuAction.ClearFormats).IsEnabled.Should().BeFalse();
    }

    private static IEnumerable<WorksheetContextMenuCommand> Flatten(IEnumerable<WorksheetContextMenuCommand> commands) =>
        commands.SelectMany(command => new[] { command }.Concat(Flatten(command.Children)));
}
