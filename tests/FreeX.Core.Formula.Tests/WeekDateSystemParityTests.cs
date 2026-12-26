using FluentAssertions;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Formula.Tests;

public sealed class WeekDateSystemParityTests
{
    [Theory]
    [InlineData("=WEEKDAY(\"1/1/2024\")", 2)]
    [InlineData("=ISOWEEKNUM(\"1/1/2021\")", 53)]
    [InlineData("=WEEKNUM(\"1/1/2024\")", 53)]
    [InlineData("=WEEKNUM(\"6/1/2024\")", 23)]
    [InlineData("=WEEKNUM(\"1/1/2021\",21)", 52)]
    [InlineData("=WEEKNUM(\"0\")", 0)]
    [InlineData("=WEEKNUM(0)", 1)]
    [InlineData("=WEEKDAY(1.999999999)", 1)]
    [InlineData("=WEEKDAY(TRUE)", 7)]
    [InlineData("=ISOWEEKNUM(FALSE)", 53)]
    public void UsesExcel1904CalendarAndArgumentKinds(string formula, double expected)
    {
        var workbook = new Workbook { Uses1904DateSystem = true };
        var sheet = workbook.AddSheet("S");
        new FormulaEvaluator().Evaluate(formula, sheet, workbook).Should().Be(new NumberValue(expected));
    }

    [Fact]
    public void WeeknumTextCellUsesWorkbookCalendar()
    {
        var workbook = new Workbook { Uses1904DateSystem = true };
        var sheet = workbook.AddSheet("S");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("1/1/2024"));
        new FormulaEvaluator().Evaluate("=WEEKNUM(A1)", sheet, workbook).Should().Be(new NumberValue(1));
    }

    [Theory]
    [InlineData("=WEEKNUM(0)", 0)]
    [InlineData("=WEEKNUM(0,2)", 1)]
    [InlineData("=WEEKNUM(0,21)", 52)]
    [InlineData("=WEEKDAY(1.999999999)", 2)]
    [InlineData("=WEEKDAY(1+86399.4/86400)", 1)]
    [InlineData("=WEEKDAY(1+86399.5/86400)", 2)]
    [InlineData("=WEEKNUM(2958465.5)", 53)]
    [InlineData("=WEEKDAY(2958465.5)", 6)]
    [InlineData("=ISOWEEKNUM(2958465.5)", 52)]
    [InlineData("=WEEKNUM(1,)", 1)]
    public void HandlesSerialBoundariesAndReturnTypes(string formula, double expected)
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("S");
        new FormulaEvaluator().Evaluate(formula, sheet, workbook).Should().Be(new NumberValue(expected));
    }

    [Theory]
    [InlineData("=WEEKNUM(TRUE)")]
    [InlineData("=WEEKNUM(1,TRUE)")]
    [InlineData("=WEEKDAY(\"bad\")")]
    [InlineData("=WEEKNUM(\"bad\")")]
    [InlineData("=ISOWEEKNUM(\"bad\")")]
    [InlineData("=WEEKDAY(\"12/31/1899\")")]
    public void InvalidTextOrLogicalArgumentsReturnValue(string formula)
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("S");
        new FormulaEvaluator().Evaluate(formula, sheet, workbook).Should().Be(ErrorValue.Value);
    }

    [Theory]
    [InlineData("=WEEKNUM(0,0)")]
    [InlineData("=WEEKNUM(0,99)")]
    [InlineData("=WEEKDAY(1,0)")]
    [InlineData("=WEEKDAY(2958465.999999999)")]
    public void InvalidReturnTypesOrDatesReturnNum(string formula)
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("S");
        new FormulaEvaluator().Evaluate(formula, sheet, workbook).Should().Be(ErrorValue.Num);
    }
}
