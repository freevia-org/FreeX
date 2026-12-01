using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

/// <summary>Data > Consolidate behaviours pinned against real Excel (Range.Consolidate via COM).</summary>
public class ConsolidateExcelParityTests
{
    private static Sheet Consolidate(string[][][] sources, ConsolidateFunction function, bool top, bool left)
    {
        var wb = new Workbook("t");
        var ranges = new List<GridRange>();
        foreach (var source in sources)
        {
            var s = wb.AddSheet("S" + ranges.Count);
            for (var r = 0; r < source.Length; r++)
                for (var c = 0; c < source[r].Length; c++)
                {
                    var text = source[r][c];
                    if (text.Length == 0) continue;
                    var addr = new CellAddress(s.Id, (uint)r + 1, (uint)c + 1);
                    s.SetCell(addr, double.TryParse(text, out var n) ? new NumberValue(n) : new TextValue(text));
                }

            ranges.Add(new GridRange(new CellAddress(s.Id, 1, 1), new CellAddress(s.Id, (uint)source.Length, (uint)source.Max(r => r.Length))));
        }

        var dest = wb.AddSheet("Dest");
        new ConsolidateCommand(ranges, new CellAddress(dest.Id, 1, 1), function, top, left).Apply(new TestCommandContext(wb)).Success.Should().BeTrue();
        return dest;
    }

    private static readonly string[][][] Regions =
    [
        [["", "Q1", "Q2"], ["East", "1", "2"], ["West", "3", "4"]],
        [["", "Q2", "Q1"], ["West", "30", "40"], ["East", "10", "20"], ["North", "5", "6"]],
    ];

    [Fact]
    public void By_labels_leaves_cells_with_no_contributing_source_empty()
    {
        var dest = Consolidate([[["", "Q1"], ["a", "1"], ["c", ""]], [["", "Q2"], ["a", "2"], ["d", "4"]]], ConsolidateFunction.Sum, true, true);
        // c has no Q1 value anywhere and a has no Q2... a: Q1=1, Q2=2; c: nothing; d: Q2=4.
        dest.GetValue(3, 2).Should().BeOfType<BlankValue>();
        dest.GetValue(3, 3).Should().BeOfType<BlankValue>();
    }

    [Fact]
    public void Rows_with_an_empty_label_are_ignored_when_consolidating_by_left_column()
    {
        var dest = Consolidate(Regions, ConsolidateFunction.Sum, false, true);
        dest.GetValue(1, 1).Should().Be(new TextValue("East"));
        dest.GetValue(1, 2).Should().Be(new NumberValue(11));
        dest.GetValue(3, 1).Should().Be(new TextValue("North"));
    }

    [Fact]
    public void Columns_with_an_empty_label_are_ignored_when_consolidating_by_top_row()
    {
        var dest = Consolidate(Regions, ConsolidateFunction.Sum, true, false);
        dest.GetValue(1, 1).Should().Be(new TextValue("Q1"));
        dest.GetValue(2, 1).Should().Be(new NumberValue(41));
    }

    [Fact]
    public void Sample_standard_deviation_of_a_single_value_is_a_divide_by_zero_error()
    {
        var dest = Consolidate(Regions, ConsolidateFunction.StdDev, true, true);
        dest.GetValue(4, 2).Should().Be(ErrorValue.DivByZero); // North has a single value per quarter
        dest.GetValue(2, 2).Should().BeOfType<NumberValue>();
    }

    [Fact]
    public void Positional_consolidation_leaves_a_cell_empty_when_all_sources_are_blank()
    {
        var dest = Consolidate([[["1", ""], ["x", "5"]], [["2", ""], ["", "6"]]], ConsolidateFunction.Sum, false, false);
        dest.GetValue(1, 1).Should().Be(new NumberValue(3));
        dest.GetValue(1, 2).Should().BeOfType<BlankValue>();
        dest.GetValue(2, 1).Should().BeOfType<BlankValue>();
        dest.GetValue(2, 2).Should().Be(new NumberValue(11));
    }
}
