using FluentAssertions;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Formula.Tests;

public sealed class DateFractionalComponentsTests
{
    [Theory]
    [InlineData("=DATE(2024,-0.1,1)", 2023, 11, 1)]
    [InlineData("=DATE(2024,-1.1,1)", 2023, 10, 1)]
    [InlineData("=DATE(2024,1,-0.1)", 2023, 12, 30)]
    [InlineData("=DATE(2024,1,-1.1)", 2023, 12, 29)]
    [InlineData("=DATE(2024.9,1,1.9)", 2024, 1, 1)]
    public void Components_FloorBeforeRollover(string formula, int year, int month, int day)
    {
        var workbook = new Workbook("T");
        var sheet = workbook.AddSheet("S");
        var expected = new NumberValue(new DateTime(year, month, day).ToOADate());
        new FormulaEvaluator().Evaluate(formula, sheet, workbook).Should().Be(expected);
    }
}
