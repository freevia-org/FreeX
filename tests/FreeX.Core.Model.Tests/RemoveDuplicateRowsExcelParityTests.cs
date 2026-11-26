using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

/// <summary>Remove Duplicates behaviours pinned against real Excel (Range.RemoveDuplicates via COM).</summary>
public class RemoveDuplicateRowsExcelParityTests
{
    private static (Workbook wb, Sheet sheet) Run(params (double Value, string? Format)[] values)
    {
        var wb = new Workbook("t");
        var sheet = wb.AddSheet("S");
        for (var i = 0; i < values.Length; i++)
        {
            var addr = new CellAddress(sheet.Id, (uint)i + 1, 1);
            sheet.SetCell(addr, new NumberValue(values[i].Value));
            if (values[i].Format is { } format)
                sheet.GetCell(addr)!.StyleId = wb.RegisterStyle(new CellStyle { NumberFormat = format });
        }

        var range = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, (uint)values.Length, 1));
        new RemoveDuplicateRowsCommand(sheet.Id, range, [0u]).Apply(new TestCommandContext(wb)).Success.Should().BeTrue();
        return (wb, sheet);
    }

    private static int Remaining(Sheet sheet, int rows) =>
        Enumerable.Range(1, rows).Count(r => sheet.GetValue((uint)r, 1) is not BlankValue);

    [Fact]
    public void Same_number_shown_two_different_ways_is_not_a_duplicate() =>
        Remaining(Run((1, null), (1, "0.00")).sheet, 2).Should().Be(2);

    [Fact]
    public void Different_numbers_that_display_alike_are_not_duplicates() =>
        Remaining(Run((0.5, "0.0"), (0.54, "0.0")).sheet, 2).Should().Be(2);

    [Fact]
    public void Identical_number_with_identical_display_is_a_duplicate() =>
        Remaining(Run((1, "0.00"), (1, "0.00"), (2, "0.00")).sheet, 3).Should().Be(2);

    [Fact]
    public void General_numbers_with_equal_value_are_duplicates() =>
        Remaining(Run((1, null), (1.0, null)).sheet, 2).Should().Be(1);
}
