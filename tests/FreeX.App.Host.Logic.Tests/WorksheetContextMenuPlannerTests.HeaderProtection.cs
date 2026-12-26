using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.App.Host.Tests;

public sealed partial class WorksheetContextMenuPlannerTests
{
    [Theory]
    [InlineData(WorksheetContextMenuTargetKind.RowSelection, WorksheetContextMenuAction.InsertRowAbove,
        WorksheetContextMenuAction.DeleteRows, WorksheetContextMenuAction.RowHeight,
        WorksheetContextMenuAction.HideRows, WorksheetContextMenuAction.UnhideRows,
        SheetProtectionPermission.InsertRows, SheetProtectionPermission.DeleteRows, SheetProtectionPermission.FormatRows)]
    [InlineData(WorksheetContextMenuTargetKind.ColumnSelection, WorksheetContextMenuAction.InsertColumnLeft,
        WorksheetContextMenuAction.DeleteColumns, WorksheetContextMenuAction.ColumnWidth,
        WorksheetContextMenuAction.HideColumns, WorksheetContextMenuAction.UnhideColumns,
        SheetProtectionPermission.InsertColumns, SheetProtectionPermission.DeleteColumns, SheetProtectionPermission.FormatColumns)]
    public void HeaderMenus_RespectIndependentProtectionPermissions(
        WorksheetContextMenuTargetKind target, WorksheetContextMenuAction insert, WorksheetContextMenuAction delete,
        WorksheetContextMenuAction size, WorksheetContextMenuAction hide, WorksheetContextMenuAction unhide,
        SheetProtectionPermission insertPermission, SheetProtectionPermission deletePermission,
        SheetProtectionPermission formatPermission)
    {
        WorksheetContextMenuCommand[] Menu(params SheetProtectionPermission[] permissions) =>
            FlattenAllCommands(WorksheetContextMenuPlanner.BuildCommands(target, WorksheetContextMenuState.Default with
            {
                Protection = permissions.ToHashSet()
            })).ToArray();

        var actions = new[] { insert, delete, size, hide, unhide, WorksheetContextMenuAction.FormatCells };
        var unprotected = WorksheetContextMenuPlanner.BuildCommands(target);
        foreach (var action in actions)
            Find(unprotected, action).IsEnabled.Should().BeTrue();

        var protectedMenu = Menu();
        foreach (var action in actions)
            Find(protectedMenu, action).IsEnabled.Should().BeFalse();
        Find(protectedMenu, WorksheetContextMenuAction.Copy).IsEnabled.Should().BeTrue();

        foreach (var (permission, enabled) in new[]
                 {
                     (insertPermission, new[] { insert }),
                     (deletePermission, new[] { delete }),
                     (formatPermission, new[] { size, hide, unhide }),
                     (SheetProtectionPermission.FormatCells, new[] { WorksheetContextMenuAction.FormatCells })
                 })
        {
            var menu = Menu(permission);
            foreach (var action in actions)
                Find(menu, action).IsEnabled.Should().Be(enabled.Contains(action));
        }

        var mixed = Menu(insertPermission, formatPermission);
        Find(mixed, insert).IsEnabled.Should().BeTrue();
        Find(mixed, delete).IsEnabled.Should().BeFalse();
        Find(mixed, hide).IsEnabled.Should().BeTrue();
    }
}
