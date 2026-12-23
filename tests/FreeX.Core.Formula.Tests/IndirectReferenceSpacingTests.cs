using FluentAssertions;
using FreeX.Core.Formula;
using FreeX.Core.Model;
using Xunit;

namespace FreeX.Core.Formula.Tests;

public sealed class IndirectReferenceSpacingTests
{
    [Theory]
    [InlineData(" A1", true)]
    [InlineData("  A1:A2", true)]
    [InlineData(" A1 ", true)]
    [InlineData(" A1", false)]
    public void LeadingSpaceReturnsRefError(string reference, bool a1)
    {
        var sheet = new Sheet(SheetId.New(), "S");
        var formula = $"=INDIRECT(\"{reference}\",{(a1 ? "TRUE" : "FALSE")})";
        new FormulaEvaluator().Evaluate(formula, sheet).Should().Be(ErrorValue.Ref);
    }

    [Theory]
    [InlineData("A1 ")]
    [InlineData("A1  ")]
    [InlineData("A1 : A2")]
    [InlineData("S! A1")]
    public void TrailingAndRangeOperatorSpacesRemainAccepted(string reference)
    {
        var workbook = new Workbook("Test");
        var sheet = workbook.AddSheet("S");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(7));
        new FormulaEvaluator().Evaluate($"=SUM(INDIRECT(\"{reference}\"))", sheet, workbook)
            .Should().Be(new NumberValue(7));
    }
}
