using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

/// <summary>
/// Like Excel, applying a number format widens a default-width column whose numbers would
/// otherwise show as "####" (Ctrl+Shift+# on 45000 shows 15-Mar-23), and leaves a column the
/// user sized alone.
/// </summary>
public sealed class NumberFormatColumnWidenTests
{
    [Fact]
    public void DateFormat_WidensADefaultColumnThatWouldShowHashes()
    {
        var (workbook, sheet, range) = Create(45000);

        var commands = SelectionStyleCommandPlanner.CreateNumberFormatColumnWidenCommands(
            workbook, [sheet.Id], [range], new StyleDiff(NumberFormat: "d-mmm-yy"));

        commands.Should().ContainSingle().Which.Should().BeOfType<SetColumnWidthCommand>();
    }

    [Fact]
    public void FormatThatFits_LeavesTheColumnAlone()
    {
        var (workbook, sheet, range) = Create(0.5);

        SelectionStyleCommandPlanner.CreateNumberFormatColumnWidenCommands(
            workbook, [sheet.Id], [range], new StyleDiff(NumberFormat: "0%")).Should().BeEmpty();
    }

    [Fact]
    public void ColumnTheUserSized_IsNotWidened()
    {
        var (workbook, sheet, range) = Create(45000);
        sheet.ColumnWidths[1] = 5;

        SelectionStyleCommandPlanner.CreateNumberFormatColumnWidenCommands(
            workbook, [sheet.Id], [range], new StyleDiff(NumberFormat: "d-mmm-yy")).Should().BeEmpty();
    }

    private static (Workbook, Sheet, GridRange) Create(double value)
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var a1 = new CellAddress(sheet.Id, 1, 1);
        sheet.SetCell(a1, new NumberValue(value));
        return (workbook, sheet, new GridRange(a1, a1));
    }
}
