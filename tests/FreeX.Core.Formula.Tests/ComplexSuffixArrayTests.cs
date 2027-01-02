using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.Formula.Tests;

// Results checked in Excel 365 (build 20729). The suffix is taken item by item, like the other two
// arguments, and checked before them; an empty suffix is "i".
public sealed class ComplexSuffixArrayTests
{
    private readonly FormulaEvaluator _eval = new();

    [Theory]
    [InlineData("=COMPLEX({1,2},3,\"k\")", "#VALUE!|#VALUE!")]
    [InlineData("=COMPLEX(1,{3;4},\"k\")", "#VALUE!|#VALUE!")]
    [InlineData("=COMPLEX({1,#N/A},3,\"k\")", "#VALUE!|#VALUE!")]
    [InlineData("=COMPLEX({1,\"x\"},3,\"k\")", "#VALUE!|#VALUE!")]
    [InlineData("=COMPLEX({1,2},{3;4},\"k\")", "#VALUE!|#VALUE!|#VALUE!|#VALUE!")]
    [InlineData("=COMPLEX({1,2},3,\"I\")", "#VALUE!|#VALUE!")]
    [InlineData("=COMPLEX({1,2},3,\"\")", "1+3i|2+3i")]
    [InlineData("=COMPLEX({1,2},3,#N/A)", "#N/A|#N/A")]
    [InlineData("=COMPLEX({1,#DIV/0!},3,#N/A)", "#N/A|#N/A")]
    [InlineData("=COMPLEX(1,2,{\"i\",\"k\"})", "1+2i|#VALUE!")]
    [InlineData("=COMPLEX({1,2},3,{\"i\";\"k\"})", "1+3i|2+3i|#VALUE!|#VALUE!")]
    [InlineData("=COMPLEX(1,3,\"\")", "1+3i")]
    [InlineData("=COMPLEX(1,3,)", "1+3i")]
    [InlineData("=COMPLEX(#N/A,3,\"k\")", "#VALUE!")]
    [InlineData("=COMPLEX(\"x\",3,\"k\")", "#VALUE!")]
    [InlineData("=COMPLEX(1,#DIV/0!,#N/A)", "#N/A")]
    [InlineData("=COMPLEX(#N/A,3,\"\")", "#N/A")]
    [InlineData("=COMPLEX(1,2,1)", "#VALUE!")]
    [InlineData("=COMPLEX(1,2,TRUE)", "#VALUE!")]
    public void Complex_MatchesExcel(string formula, string expected)
    {
        var result = _eval.Evaluate(formula, new Sheet(SheetId.New(), "S"));
        var items = result is RangeValue range
            ? range.Cells.Cast<ScalarValue>().ToList()
            : [result];
        string.Join("|", items.Select(Show)).Should().Be(expected);
    }

    private static string Show(ScalarValue value) => value switch
    {
        TextValue text => text.Value,
        ErrorValue error => error.Code,
        _ => value.ToString() ?? "",
    };
}
