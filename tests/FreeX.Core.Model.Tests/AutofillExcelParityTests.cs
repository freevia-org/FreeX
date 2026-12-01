using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

/// <summary>
/// Fill-handle behaviours pinned against real Excel (Range.AutoFill via COM): quarter cycles,
/// ordinals, month-stepping dates, lone times, mirrored trailing numbers, and seed blocks that mix
/// numbers, text and blank cells.
/// </summary>
public class AutofillExcelParityTests
{
    private static string[] FillDown(object?[] seeds, int count, AutofillMode mode = AutofillMode.Default, bool up = false)
    {
        var wb = new Workbook("t");
        var sheet = wb.AddSheet("Sheet1");
        var ctx = new TestCommandContext(wb);
        var n = seeds.Length;
        var seedStart = up ? count : 0;
        for (var i = 0; i < n; i++)
        {
            var addr = new CellAddress(sheet.Id, (uint)(seedStart + i + 1), 1);
            switch (seeds[i])
            {
                case null: break;
                case double d: sheet.SetCell(addr, new NumberValue(d)); break;
                case DateTime dt: sheet.SetCell(addr, DateTimeValue.FromDateTime(dt)); break;
                case DateTimeValue tv: sheet.SetCell(addr, tv); break;
                case string t: sheet.SetCell(addr, new TextValue(t)); break;
            }
        }

        CellAddress At(int idx) => new(sheet.Id, (uint)(idx + 1), 1);
        var source = new GridRange(At(seedStart), At(seedStart + n - 1));
        var fill = up ? new GridRange(At(0), At(count - 1)) : new GridRange(At(n), At(n + count - 1));
        new AutofillCommand(sheet.Id, source, fill) { Mode = mode }.Apply(ctx);

        var result = new List<string>();
        for (var i = 0; i < n + count; i++)
        {
            result.Add(sheet.GetValue(At(i)) switch
            {
                NumberValue num => num.Value.ToString("G10", System.Globalization.CultureInfo.InvariantCulture),
                DateTimeValue dt => dt.ToDateTime().ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture),
                TextValue text => text.Value,
                _ => string.Empty,
            });
        }

        return [.. result];
    }

    [Theory]
    [InlineData("Q1", "Q1,Q2,Q3,Q4,Q1,Q2")]
    [InlineData("Q4", "Q4,Q1,Q2,Q3,Q4,Q1")]
    [InlineData("Qtr1", "Qtr1,Qtr2,Qtr3,Qtr4,Qtr1,Qtr2")]
    [InlineData("Quarter 1", "Quarter 1,Quarter 2,Quarter 3,Quarter 4,Quarter 1,Quarter 2")]
    [InlineData("Qtr 3", "Qtr 3,Qtr 4,Qtr 1,Qtr 2,Qtr 3,Qtr 4")]
    public void Quarter_labels_cycle_through_four_quarters(string seed, string expected) =>
        FillDown([seed], 5).Should().Equal(expected.Split(','));

    [Fact]
    public void Quarter_pair_with_gap_keeps_its_step_around_the_cycle() =>
        FillDown(["Q3", "Q4"], 4).Should().Equal("Q3", "Q4", "Q1", "Q2", "Q3", "Q4");

    [Theory]
    [InlineData("1st", "1st,2nd,3rd,4th,5th,6th")]
    [InlineData("1ST", "1ST,2nd,3rd,4th,5th,6th")]
    [InlineData("11th", "11th,12th,13th,14th,15th,16th")]
    [InlineData("21st", "21st,22nd,23rd,24th,25th,26th")]
    [InlineData("0th", "0th,1st,2nd,3rd,4th,5th")]
    public void Ordinals_continue_with_their_english_suffix(string seed, string expected) =>
        FillDown([seed], 5).Should().Equal(expected.Split(','));

    [Fact]
    public void Ordinal_pair_continues_its_step() =>
        FillDown(["2nd", "4th"], 3).Should().Equal("2nd", "4th", "6th", "8th", "10th");

    [Fact]
    public void Trailing_number_dragged_up_mirrors_instead_of_going_negative() =>
        FillDown(["Item 1"], 5, up: true).Should().Equal("Item 4", "Item 3", "Item 2", "Item 1", "Item 0", "Item 1");

    [Fact]
    public void Trailing_number_without_leading_zeros_drops_padding_when_it_shrinks() =>
        FillDown(["Item 10"], 5, up: true).Should().Equal("Item 5", "Item 6", "Item 7", "Item 8", "Item 9", "Item 10");

    [Fact]
    public void Trailing_number_with_leading_zeros_keeps_padding() =>
        FillDown(["Item 007"], 3).Should().Equal("Item 007", "Item 008", "Item 009", "Item 010");

    [Fact]
    public void Two_dates_a_month_apart_continue_month_by_month() =>
        FillDown([new DateTime(2024, 1, 1), new DateTime(2024, 2, 1)], 3)
            .Should().Equal("2024-01-01 00:00", "2024-02-01 00:00", "2024-03-01 00:00", "2024-04-01 00:00", "2024-05-01 00:00");

    [Fact]
    public void Two_month_end_dates_keep_landing_on_month_ends() =>
        FillDown([new DateTime(2024, 1, 31), new DateTime(2024, 2, 29)], 3)
            .Should().Equal("2024-01-31 00:00", "2024-02-29 00:00", "2024-03-31 00:00", "2024-04-30 00:00", "2024-05-31 00:00");

    [Fact]
    public void Two_dates_a_year_apart_continue_year_by_year() =>
        FillDown([new DateTime(2024, 1, 1), new DateTime(2025, 1, 1)], 2)
            .Should().Equal("2024-01-01 00:00", "2025-01-01 00:00", "2026-01-01 00:00", "2027-01-01 00:00");

    [Fact]
    public void Quarterly_month_end_dates_continue_quarterly() =>
        FillDown([new DateTime(2024, 3, 31), new DateTime(2024, 6, 30)], 2)
            .Should().Equal("2024-03-31 00:00", "2024-06-30 00:00", "2024-09-30 00:00", "2024-12-31 00:00");

    [Fact]
    public void Weekly_dates_still_step_by_days() =>
        FillDown([new DateTime(2024, 1, 1), new DateTime(2024, 1, 8)], 2)
            .Should().Equal("2024-01-01 00:00", "2024-01-08 00:00", "2024-01-15 00:00", "2024-01-22 00:00");

    [Fact]
    public void Three_dates_with_uneven_gaps_repeat_instead_of_fitting_a_trend() =>
        FillDown([new DateTime(2024, 1, 1), new DateTime(2024, 2, 3), new DateTime(2024, 3, 5)], 3)
            .Should().Equal("2024-01-01 00:00", "2024-02-03 00:00", "2024-03-05 00:00", "2024-01-01 00:00", "2024-02-03 00:00", "2024-03-05 00:00");

    [Fact]
    public void Lone_time_of_day_steps_by_an_hour() =>
        FillDown([DateTimeValue.FromDateTime(new DateTime(1899, 12, 30, 9, 0, 0))], 3)
            .Select(t => t[^5..]).Should().Equal("09:00", "10:00", "11:00", "12:00");

    [Fact]
    public void Number_next_to_text_advances_while_the_text_repeats() =>
        FillDown([1d, "a"], 5).Should().Equal("1", "a", "2", "a", "3", "a", "4");

    [Fact]
    public void Text_then_number_advances_the_number() =>
        FillDown(["a", 1d], 5).Should().Equal("a", "1", "a", "2", "a", "3", "a");

    [Fact]
    public void Two_numbers_next_to_text_continue_as_one_series() =>
        FillDown([1d, 5d, "a"], 5).Should().Equal("1", "5", "a", "9", "13", "a", "17", "21");

    [Fact]
    public void Numbered_text_next_to_plain_text_advances_only_the_numbered_one() =>
        FillDown(["Item 1", "x"], 5).Should().Equal("Item 1", "x", "Item 2", "x", "Item 3", "x", "Item 4");

    [Fact]
    public void Month_name_next_to_text_advances_the_month() =>
        FillDown(["Jan", "x", "Feb"], 3).Should().Equal("Jan", "x", "Feb", "Feb", "x", "Mar");

    [Fact]
    public void Number_with_blank_neighbour_still_advances_and_the_blank_stays_blank() =>
        FillDown([1d, null], 5).Should().Equal("1", "", "2", "", "3", "", "4");

    [Fact]
    public void Copy_cells_repeats_blank_gaps_without_advancing() =>
        FillDown([1d, null], 5, AutofillMode.CopyCells).Should().Equal("1", "", "1", "", "1", "", "1");

    [Fact]
    public void Number_before_blank_dragged_up_counts_down()
    {
        var result = FillDown([null, 1d], 5, up: true);
        result.Should().Equal("-2", "", "-1", "", "0", "", "1");
    }
}
