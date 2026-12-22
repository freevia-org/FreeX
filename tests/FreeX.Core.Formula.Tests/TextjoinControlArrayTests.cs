using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.Formula.Tests;

public partial class FunctionLibraryTests
{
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
