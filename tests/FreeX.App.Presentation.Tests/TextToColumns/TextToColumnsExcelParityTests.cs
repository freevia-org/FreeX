using FluentAssertions;
using FreeX.App.Presentation.TextToColumns;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.TextToColumns;

/// <summary>Text to Columns behaviours pinned against real Excel (Range.TextToColumns via COM).</summary>
public class TextToColumnsExcelParityTests
{
    private static IReadOnlyList<ScalarValue> Split(string line, string delimiters, bool fixedWidth = false, params int[] breaks)
    {
        var wb = new Workbook("t");
        var sheet = wb.AddSheet("S");
        var a1 = new CellAddress(sheet.Id, 1, 1);
        sheet.SetCell(a1, new TextValue(line));
        var range = new GridRange(a1, a1);
        var edits = fixedWidth
            ? TextToColumnsApplyPlanner.BuildFixedWidthEdits(sheet, range, a1, breaks)
            : TextToColumnsApplyPlanner.BuildEdits(sheet, range, a1, delimiters, '"', false);
        return edits.OrderBy(e => e.Address.Col).Select(e => e.NewCell.Value).ToList();
    }

    [Fact]
    public void Empty_fields_become_empty_cells_not_empty_text()
    {
        var values = Split("a,,c", ",");
        values.Should().Equal(new TextValue("a"), BlankValue.Instance, new TextValue("c"));
    }

    [Fact]
    public void Delimited_fields_keep_their_surrounding_spaces()
    {
        Split("  a , b ", ",").Should().Equal(new TextValue("  a "), new TextValue(" b "));
    }

    [Fact]
    public void Delimited_numbers_with_spaces_are_still_numbers()
    {
        Split("1, 2", ",").Should().Equal(new NumberValue(1), new NumberValue(2));
    }

    [Fact]
    public void Fixed_width_fields_are_trimmed()
    {
        Split("ab cd ef", "", true, 3, 6).Should().Equal(new TextValue("ab"), new TextValue("cd"), new TextValue("ef"));
    }

    [Theory]
    [InlineData("10%", 0.1)]
    [InlineData("$5", 5d)]
    [InlineData("(5)", -5d)]
    [InlineData("$1,234.50", 1234.5)]
    public void General_format_recognises_percent_currency_and_accounting_negatives(string text, double expected)
    {
        Split(text + ";x", ";")[0].Should().Be(new NumberValue(expected));
    }

    [Fact]
    public void General_format_recognises_times_and_error_values()
    {
        using var cultureScope = TestCultureScope.CurrentCulture("en-US");
        Split("12:30,#N/A", ",")[0].Should().BeOfType<DateTimeValue>().Which.Value.Should().BeApproximately(0.5208333333, 1e-9);
        Split("12:30,#N/A", ",")[1].Should().Be(new ErrorValue("#N/A"));
    }

    [Fact]
    public void A_field_starting_with_equals_becomes_a_formula_and_an_apostrophe_on_the_first_field_is_dropped()
    {
        var wb = new Workbook("t");
        var sheet = wb.AddSheet("S");
        var a1 = new CellAddress(sheet.Id, 1, 1);
        sheet.SetCell(a1, new TextValue("=A1,@x"));
        var edits = TextToColumnsApplyPlanner.BuildEdits(sheet, new GridRange(a1, a1), a1, ",", '"', false);
        edits.OrderBy(e => e.Address.Col).First().NewCell.FormulaText.Should().Be("A1");

        Split("'q,r", ",")[0].Should().Be(new TextValue("q"));
    }

    [Fact]
    public void A_date_order_that_does_not_fit_falls_back_to_general_recognition()
    {
        using var cultureScope = TestCultureScope.CurrentCulture("en-US");
        var values = TextToColumnsApplyPlanner.BuildEdits(
            Seed("1/2/2024"), new GridRange(new CellAddress(SeedSheet.Id, 1, 1), new CellAddress(SeedSheet.Id, 1, 1)),
            new CellAddress(SeedSheet.Id, 1, 1), ",", '"', false, [TextToColumnsColumnFormat.DateYMD]);
        values[0].NewCell.Value.Should().BeOfType<DateTimeValue>();
    }

    private static Sheet SeedSheet = null!;

    private static Sheet Seed(string text)
    {
        var wb = new Workbook("t");
        SeedSheet = wb.AddSheet("S");
        SeedSheet.SetCell(new CellAddress(SeedSheet.Id, 1, 1), new TextValue(text));
        return SeedSheet;
    }
}
