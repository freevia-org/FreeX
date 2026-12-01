using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

/// <summary>Data > Subtotal behaviours pinned against real Excel (Range.Subtotal via COM).</summary>
public class SubtotalExcelParityTests
{
    private static Sheet Run(string[] groups, int function, bool summaryBelow = true)
    {
        var wb = new Workbook("t");
        var sheet = wb.AddSheet("S");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("g"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("v"));
        for (var i = 0; i < groups.Length; i++)
        {
            if (groups[i].Length > 0)
                sheet.SetCell(new CellAddress(sheet.Id, (uint)i + 2, 1), new TextValue(groups[i]));
            sheet.SetCell(new CellAddress(sheet.Id, (uint)i + 2, 2), new NumberValue(i + 1));
        }

        var range = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, (uint)groups.Length + 1, 2));
        new SubtotalCommand(sheet.Id, range, 0, 1, function, false, summaryBelow).Apply(new TestCommandContext(wb)).Success.Should().BeTrue();
        return sheet;
    }

    [Theory]
    [InlineData(9, "Total")]
    [InlineData(1, "Average")]
    [InlineData(3, "Count")]
    [InlineData(2, "Count")]
    [InlineData(4, "Max")]
    [InlineData(5, "Min")]
    [InlineData(6, "Product")]
    [InlineData(7, "StdDev")]
    [InlineData(8, "StdDevp")]
    [InlineData(10, "Var")]
    [InlineData(11, "Varp")]
    public void Captions_follow_the_chosen_function(int function, string word)
    {
        var sheet = Run(["a", "a", "b"], function);
        sheet.GetValue(4, 1).Should().Be(new TextValue("a " + word));
        sheet.GetValue(7, 1).Should().Be(new TextValue("Grand " + word));
    }

    [Fact]
    public void Group_labels_match_case_insensitively()
    {
        var sheet = Run(["A", "a", "B"], 9);
        sheet.GetValue(4, 1).Should().Be(new TextValue("A Total"));
        sheet.GetCell(4, 2)!.FormulaText.Should().Be("SUBTOTAL(9,B2:B3)");
    }

    [Fact]
    public void Rows_without_a_group_label_get_no_subtotal_and_stay_in_the_grand_total()
    {
        var sheet = Run(["x", "y", "", ""], 9);
        sheet.GetValue(8, 1).Should().Be(new TextValue("Grand Total"));
        sheet.GetCell(8, 2)!.FormulaText.Should().Be("SUBTOTAL(9,B2:B7)");
    }

    [Fact]
    public void Grand_total_above_starts_below_the_first_group_subtotal()
    {
        var sheet = Run(["a", "a", "b"], 9, summaryBelow: false);
        sheet.GetValue(2, 1).Should().Be(new TextValue("Grand Total"));
        sheet.GetCell(2, 2)!.FormulaText.Should().Be("SUBTOTAL(9,B4:B7)");
    }
}
