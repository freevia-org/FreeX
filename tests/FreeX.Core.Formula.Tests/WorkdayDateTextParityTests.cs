using FluentAssertions;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Formula.Tests;

public sealed class WorkdayDateTextParityTests
{
    [Theory]
    [InlineData("=NETWORKDAYS(\"2020-01-01\",\"2020-01-07\")", 5)]
    [InlineData("=NETWORKDAYS(\"2020-01-07\",\"2020-01-01\")", -5)]
    [InlineData("=NETWORKDAYS.INTL(\"2020-01-01\",\"2020-01-07\",11)", 6)]
    [InlineData("=WORKDAY(\"2020-01-01\",5)", 43838)]
    [InlineData("=WORKDAY.INTL(\"2020-01-01\",5,11)", 43837)]
    [InlineData("=WORKDAY(\"45000\",\"2\")", 45002)]
    [InlineData("=NETWORKDAYS(\"45000\",\"46000\")", 715)]
    public void TextDatesAreCoerced(string formula, double expected)
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("S");
        new FormulaEvaluator().Evaluate(formula, sheet, workbook).Should().Be(new NumberValue(expected));
    }

    [Theory]
    [InlineData("=NETWORKDAYS(A1,A2)", 5)]
    [InlineData("=NETWORKDAYS.INTL(A1,A2,\"0000011\")", 5)]
    [InlineData("=WORKDAY(A1,5)", 43838)]
    [InlineData("=WORKDAY.INTL(A1,5,\"0000011\")", 43838)]
    public void TextDatesFromCellsAreCoerced(string formula, double expected)
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("S");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("2020-01-01"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("2020-01-07"));
        new FormulaEvaluator().Evaluate(formula, sheet, workbook).Should().Be(new NumberValue(expected));
    }

    [Theory]
    [InlineData("=NETWORKDAYS(\"bad\",1)")]
    [InlineData("=NETWORKDAYS(\"\",1)")]
    [InlineData("=NETWORKDAYS.INTL(\"bad\",1)")]
    [InlineData("=WORKDAY(\"bad\",1)")]
    [InlineData("=WORKDAY(\"\",1)")]
    [InlineData("=WORKDAY.INTL(\"bad\",1)")]
    public void InvalidDateTextReturnsValueError(string formula)
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("S");
        new FormulaEvaluator().Evaluate(formula, sheet, workbook).Should().Be(ErrorValue.Value);
    }

    [Theory]
    [InlineData("=NETWORKDAYS(\"1904-01-01\",3)", 1046)]
    [InlineData("=NETWORKDAYS.INTL(\"1904-01-01\",3,11)", 1256)]
    public void TextDatesUseTheWorkbookDateSystem(string formula, double expected)
    {
        var workbook = new Workbook { Uses1904DateSystem = true };
        var sheet = workbook.AddSheet("S");
        new FormulaEvaluator().Evaluate(formula, sheet, workbook).Should().Be(new NumberValue(expected));
    }

    [Theory]
    [InlineData("=WORKDAY(\"1904-01-01\",1)")]
    [InlineData("=WORKDAY.INTL(\"1904-01-01\",1,11)")]
    public void LiteralDateBeforeWorkbookEpochCannotProduceAWorkday(string formula)
    {
        var workbook = new Workbook { Uses1904DateSystem = true };
        var sheet = workbook.AddSheet("S");
        new FormulaEvaluator().Evaluate(formula, sheet, workbook).Should().Be(ErrorValue.Num);
    }

    [Theory]
    [InlineData("=NETWORKDAYS(A1,3)", 2)]
    [InlineData("=NETWORKDAYS.INTL(A1,3,11)", 3)]
    [InlineData("=WORKDAY(A1,1)", 3)]
    [InlineData("=WORKDAY.INTL(A1,1,11)", 1)]
    public void ReferencedTextUsesTheWorkbookCalendar(string formula, double expected)
    {
        var workbook = new Workbook { Uses1904DateSystem = true };
        var sheet = workbook.AddSheet("S");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("1904-01-01"));
        new FormulaEvaluator().Evaluate(formula, sheet, workbook).Should().Be(new NumberValue(expected));
    }
}
