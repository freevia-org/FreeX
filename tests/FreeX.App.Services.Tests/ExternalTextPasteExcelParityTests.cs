using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

/// <summary>
/// Pasting plain text into a General cell (value, inferred number format, displayed text) recorded
/// from real Excel (en-US): the same shapes typed entry recognizes.
/// </summary>
public sealed class ExternalTextPasteExcelParityTests
{
    private sealed class Context(Workbook workbook) : ICommandContext
    {
        public Workbook Workbook { get; } = workbook;
        public Sheet GetSheet(SheetId sheetId) => Workbook.GetSheet(sheetId)!;
    }

    private static (Cell cell, string format) Paste(string text)
    {
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Sheet1");
        var command = PasteCommandFactory.CreateExternalTextPasteCommand(
            sheet.Id, new CellAddress(sheet.Id, 1, 1), new[] { (IReadOnlyList<string>)new[] { text } });
        command.Apply(new Context(workbook)).Success.Should().BeTrue();
        var cell = sheet.GetCell(1, 1)!;
        return (cell, workbook.GetStyle(cell.StyleId).NumberFormat);
    }

    [Theory]
    [InlineData("50%", 0.5, "0%")]
    [InlineData("1/2/2020", 43832d, "m/d/yyyy")]
    [InlineData("1/2/2020 13:00", 43832.541666666664, "m/d/yyyy h:mm")]
    [InlineData("$5", 5d, "$#,##0_);[Red]($#,##0)")]
    [InlineData("12:30", 0.5208333333333334, "h:mm")]
    [InlineData("12:30 PM", 0.5208333333333334, "h:mm AM/PM")]
    [InlineData("25:00", 1.0416666666666667, "[h]:mm:ss")]
    [InlineData("1e3", 1000d, "0.00E+00")]
    [InlineData("1,234", 1234d, "#,##0")]
    [InlineData("1,234.50", 1234.5, "#,##0.00")]
    [InlineData("Jan 5", 0d, "d-mmm")]
    [InlineData("Mar 2020", 43891d, "mmm-yy")]
    [InlineData("1 1/2", 1.5, "# ?/?")]
    [InlineData("2020-01-05", 43835d, "m/d/yyyy")]
    public void PastedTextGetsTheValueAndNumberFormatExcelGivesIt(string text, double value, string format)
    {
        using var cultureScope = TestCultureScope.CurrentCulture("en-US");

        var (cell, numberFormat) = Paste(text);

        numberFormat.Should().Be(format);
        if (text != "Jan 5") // depends on the current year
        {
            var actual = cell.Value switch { NumberValue n => n.Value, DateTimeValue d => d.Value, _ => double.NaN };
            actual.Should().BeApproximately(value, 1e-9);
        }
    }

    [Fact]
    public void PastedErrorLiteralBecomesAnErrorValue()
    {
        using var cultureScope = TestCultureScope.CurrentCulture("en-US");

        Paste("#N/A").cell.Value.Should().Be(ErrorValue.NA);
    }

    [Fact]
    public void PastedLongDecimalIsTruncatedToFifteenSignificantDigits()
    {
        using var cultureScope = TestCultureScope.CurrentCulture("en-US");

        ((NumberValue)Paste("1.234567890123456").cell.Value).Value.Should().Be(1.23456789012345);
    }
}
