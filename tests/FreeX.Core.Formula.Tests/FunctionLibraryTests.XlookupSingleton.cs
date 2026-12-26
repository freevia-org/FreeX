using FreeX.Core.Model;
using FluentAssertions;

namespace FreeX.Core.Formula.Tests;

public partial class FunctionLibraryTests
{
    [Theory]
    [InlineData("=XLOOKUP(\"a\",A1,B1:C1)", 1, 2)]
    [InlineData("=XLOOKUP(\"a\",A1:A1,B1:C1)", 1, 2)]
    [InlineData("=XLOOKUP(\"a\",A1,B1:B2)", 2, 1)]
    [InlineData("=XLOOKUP(\"a\",A1:A1,B1:B2)", 2, 1)]
    public void Xlookup_SingleLookupCell_ReturnsEitherVector(string formula, int rows, int columns)
    {
        var sheet = MakeSheet(
            (1, 1, new TextValue("a")),
            (1, 2, new NumberValue(10)), (1, 3, new NumberValue(20)),
            (2, 2, new NumberValue(30)));

        var evaluated = _eval.Evaluate(formula, sheet);
        evaluated.Should().NotBeOfType<ErrorValue>("the lookup should return a vector, but returned {0}", evaluated);
        var result = evaluated.Should().BeOfType<RangeValue>().Subject;
        result.RowCount.Should().Be(rows);
        result.ColCount.Should().Be(columns);
        result.At(1, 1).Should().Be(new NumberValue(10));
        result.At(rows, columns).Should().Be(new NumberValue(rows == 1 ? 20 : 30));
    }
}
