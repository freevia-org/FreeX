using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.Formula.Tests;

public partial class FunctionLibraryTests
{
    [Theory]
    [InlineData("=TEXTJOIN(\"|\",\"TRUE\",A1:A3)", "a|c")]
    [InlineData("=TEXTJOIN(\"|\",\"false\",A1:A3)", "a||c")]
    [InlineData("=TEXTJOIN(\"|\",B1,A1:A3)", "a|c")]
    [InlineData("=TEXTJOIN(\"|\",B2,A1:A3)", "a||c")]
    public void Textjoin_DirectRangesAcceptLogicalTextControls(string formula, string expected)
    {
        var sheet = MakeSheet(
            (1, 1, new TextValue("a")), (3, 1, new TextValue("c")),
            (1, 2, new TextValue("TRUE")), (2, 2, new TextValue("FALSE")));

        _eval.Evaluate(formula, sheet).Should().Be(new TextValue(expected));
    }

    [Fact]
    public void Textjoin_DirectRangesRejectOtherTextControlsAndPropagateErrors()
    {
        var sheet = MakeSheet(
            (1, 1, new TextValue("a")), (2, 1, new TextValue("c")),
            (1, 2, new TextValue("0")), (2, 2, ErrorValue.NA));

        _eval.Evaluate("=TEXTJOIN(\"|\",B1,A1:A2)", sheet).Should().Be(ErrorValue.Value);
        _eval.Evaluate("=TEXTJOIN(\"|\",B2,A1:A2)", sheet).Should().Be(ErrorValue.NA);
    }

    [Fact]
    public void Textjoin_IgnoreEmptyArray_UsesFirstCellOnly()
    {
        var sheet = MakeSheet(
            (1, 1, new TextValue("-")), (1, 2, new TextValue("|")),
            (3, 1, new TextValue("a")), (3, 3, new TextValue("c")),
            (3, 5, new TextValue("e")),
            (4, 1, new BoolValue(true)), (4, 2, new BoolValue(false)), (4, 3, ErrorValue.NA));

        _eval.Evaluate("=TEXTJOIN(A1:B1,A4:C4,A3:E3)", sheet).Should().Be(new TextValue("a-c|e"));
        _eval.Evaluate("=TEXTJOIN(A1:B1,B4:C4,A3:E3)", sheet).Should().Be(new TextValue("a-|c-|e"));
        _eval.Evaluate("=TEXTJOIN(A1:B1,C4:D4,A3:E3)", sheet).Should().Be(ErrorValue.NA);
        _eval.Evaluate("=TEXTJOIN(A1:B1,D4:E4,A3:E3)", sheet).Should().Be(new TextValue("a-|c-|e"));
    }

    [Fact]
    public void Textjoin_IgnoreEmptyLogicalTextAndArrays_MatchExcel()
    {
        var sheet = MakeSheet(
            (1, 1, new TextValue("-")), (1, 2, new TextValue("|")),
            (3, 1, new TextValue("a")), (3, 3, new TextValue("c")), (3, 5, new TextValue("e")));

        _eval.Evaluate("=TEXTJOIN(A1:B1,{TRUE;FALSE},A3:E3)", sheet).Should().Be(new TextValue("a-c|e"));
        _eval.Evaluate("=TEXTJOIN(A1:B1,{FALSE;TRUE},A3:E3)", sheet).Should().Be(new TextValue("a-|c-|e"));
        _eval.Evaluate("=TEXTJOIN(A1:B1,\"TRUE\",A3:E3)", sheet).Should().Be(new TextValue("a-c|e"));
        _eval.Evaluate("=TEXTJOIN(A1:B1,\"0\",A3:E3)", sheet).Should().Be(ErrorValue.Value);
    }
}
