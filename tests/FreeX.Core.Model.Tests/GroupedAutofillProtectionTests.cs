using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

/// <summary>
/// Fill Series on grouped sheets is refused when it would write a locked cell of a protected sheet,
/// on the active sheet or on any other sheet of the group, and nothing is changed.
/// </summary>
public sealed class GroupedAutofillProtectionTests
{
    [Fact]
    public void UnprotectedGroup_IsFilledOnEverySheet()
    {
        var (workbook, active, other, command) = Build();

        command.Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();

        foreach (var sheet in new[] { active, other })
            sheet.GetCell(new CellAddress(sheet.Id, 5, 1))!.Value.Should().Be(new NumberValue(5));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void LockedCellsOfAProtectedSheetInTheGroup_RefuseTheFill(bool protectActive)
    {
        var (workbook, active, other, command) = Build();
        (protectActive ? active : other).IsProtected = true;

        command.Apply(new TestCommandContext(workbook)).Success.Should().BeFalse();

        foreach (var sheet in new[] { active, other })
        {
            for (var row = 3u; row <= 5; row++)
                sheet.GetCell(new CellAddress(sheet.Id, row, 1)).Should().BeNull($"{sheet.Name}!A{row} is not filled");
        }
    }

    private static (Workbook, Sheet, Sheet, GroupedAutofillCommand) Build()
    {
        var workbook = new Workbook("t");
        var active = workbook.AddSheet("Active");
        var other = workbook.AddSheet("Other");
        foreach (var sheet in new[] { active, other })
        {
            sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(1));
            sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new NumberValue(2));
        }

        var command = new GroupedAutofillCommand(
            active.Id,
            [active.Id, other.Id],
            [(new GridRange(new CellAddress(active.Id, 1, 1), new CellAddress(active.Id, 2, 1)),
              new GridRange(new CellAddress(active.Id, 3, 1), new CellAddress(active.Id, 5, 1)))]);
        return (workbook, active, other, command);
    }
}
