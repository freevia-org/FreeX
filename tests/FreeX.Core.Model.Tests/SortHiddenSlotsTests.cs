using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

public sealed class SortHiddenSlotsTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Sort_PreservesHiddenSlotsAndTheirContents_AndUndoRestores(bool leftToRight)
    {
        var workbook = new Workbook("Test");
        var sheet = workbook.AddSheet("Sheet1");
        var context = new TestCommandContext(workbook);
        var id = sheet.Id;
        var values = new[] { 4, 99, 2, 88, 1 };
        for (uint index = 0; index < values.Length; index++)
        {
            var position = index + 1;
            sheet.SetCell(new CellAddress(id, leftToRight ? 1u : position, leftToRight ? position : 1u), new NumberValue(values[index]));
            sheet.SetCell(new CellAddress(id, leftToRight ? 2u : position, leftToRight ? position : 2u), new TextValue($"row-{index}"));
        }

        var hidden = leftToRight ? sheet.HiddenCols : sheet.HiddenRows;
        hidden.Add(2);
        hidden.Add(4);
        var range = new GridRange(new CellAddress(id, 1, 1), new CellAddress(id, leftToRight ? 2u : 5u, leftToRight ? 5u : 2u));
        var command = new SortCommand(id, range, [new SortKey(0, true)], new SortOptions(LeftToRight: leftToRight));
        command.Apply(context).Success.Should().BeTrue();

        AssertSlots([1, 99, 2, 88, 4], ["row-4", "row-1", "row-2", "row-3", "row-0"]);
        hidden.Should().BeEquivalentTo(new[] { 2u, 4u });
        command.Revert(context);
        AssertSlots(values, ["row-0", "row-1", "row-2", "row-3", "row-4"]);
        hidden.Should().BeEquivalentTo(new[] { 2u, 4u });

        void AssertSlots(int[] expected, string[] labels)
        {
            for (uint index = 0; index < expected.Length; index++)
            {
                var position = index + 1;
                sheet.GetValue(leftToRight ? 1u : position, leftToRight ? position : 1u).Should().Be(new NumberValue(expected[index]));
                sheet.GetValue(leftToRight ? 2u : position, leftToRight ? position : 2u).Should().Be(new TextValue(labels[index]));
            }
        }
    }
}
