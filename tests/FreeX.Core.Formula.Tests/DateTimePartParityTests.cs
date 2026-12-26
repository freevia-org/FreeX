using FluentAssertions;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Formula.Tests;

public sealed class DateTimePartParityTests
{
    [Theory]
    [InlineData("=YEAR(\"2024-01-02\")", 2024)]
    [InlineData("=MONTH(\"1/2/2024\")", 1)]
    [InlineData("=DAY(\"1/2/2024\")", 2)]
    [InlineData("=HOUR(\"12:30\")", 12)]
    [InlineData("=MINUTE(\"12:30\")", 30)]
    [InlineData("=SECOND(\"12:30:45\")", 45)]
    [InlineData("=DAY(60.5)", 29)]
    [InlineData("=DAY(\"2/29/1900 12:30\")", 29)]
    [InlineData("=DAY(59.999999999)", 29)]
    [InlineData("=DAY(60.999999999)", 1)]
    [InlineData("=DAY(\"2/28/1900 23:59:59.9\")", 29)]
    [InlineData("=SECOND(\"00:00:00.5\")", 1)]
    [InlineData("=HOUR(\"25:30\")", 1)]
    [InlineData("=YEAR(\" 45293 \")", 2024)]
    [InlineData("=DAY(\"12:30\")", 0)]
    public void ExtractsExcelDateAndTimeParts(string formula, double expected)
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("S");
        new FormulaEvaluator().Evaluate(formula, sheet, workbook).Should().Be(new NumberValue(expected));
    }

    [Theory]
    [InlineData("=YEAR(\"2024-01-02\")", 2024)]
    [InlineData("=MONTH(\"1/1/2024\")", 1)]
    [InlineData("=DAY(\"12:30\")", 1)]
    [InlineData("=DAY(0.999999999)", 2)]
    [InlineData("=HOUR(\"1/1/2024 12:30\")", 12)]
    public void TextAndSerialsUseTheWorkbookEpoch(string formula, double expected)
    {
        var workbook = new Workbook { Uses1904DateSystem = true };
        var sheet = workbook.AddSheet("S");
        new FormulaEvaluator().Evaluate(formula, sheet, workbook).Should().Be(new NumberValue(expected));
    }

    [Theory]
    [InlineData("=YEAR(\"bad\")")]
    [InlineData("=MONTH(\"\")")]
    [InlineData("=HOUR(\"2024-01-02T12:30:00\")")]
    [InlineData("=DAY(\"12/31/1899\")")]
    public void InvalidTextReturnsValueError(string formula)
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("S");
        new FormulaEvaluator().Evaluate(formula, sheet, workbook).Should().Be(ErrorValue.Value);
    }

    [Theory]
    [InlineData("=YEAR(\"1/1/1900\")")]
    [InlineData("=DAY(\"2/29/1900 12:30\")")]
    public void TextBefore1904EpochReturnsValueError(string formula)
    {
        var workbook = new Workbook { Uses1904DateSystem = true };
        var sheet = workbook.AddSheet("S");
        new FormulaEvaluator().Evaluate(formula, sheet, workbook).Should().Be(ErrorValue.Value);
    }

    [Theory]
    [InlineData("=YEAR(-1)")]
    [InlineData("=HOUR(2957004)")]
    [InlineData("=HOUR(2957003.999999999)")]
    public void OutOfRangeSerialReturnsNumIn1904System(string formula)
    {
        var workbook = new Workbook { Uses1904DateSystem = true };
        var sheet = workbook.AddSheet("S");
        new FormulaEvaluator().Evaluate(formula, sheet, workbook).Should().Be(ErrorValue.Num);
    }

    [Theory]
    [InlineData("=DAY(2958465.999999999)")]
    [InlineData("=SECOND(2958465.999999999)")]
    public void MidnightCarryPastLastDateReturnsNum(string formula)
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("S");
        new FormulaEvaluator().Evaluate(formula, sheet, workbook).Should().Be(ErrorValue.Num);
    }

    [Fact]
    public void TextCellsAndErrorsAreHandledElementwise()
    {
        var workbook = new Workbook { Uses1904DateSystem = true };
        var sheet = workbook.AddSheet("S");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("1/1/1904"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("bad"));
        var result = new FormulaEvaluator().Evaluate("=DAY(A1:A2)", sheet, workbook).Should().BeOfType<RangeValue>().Subject;
        result.Cells[0, 0].Should().Be(new NumberValue(1));
        result.Cells[1, 0].Should().Be(ErrorValue.Value);
    }
}
