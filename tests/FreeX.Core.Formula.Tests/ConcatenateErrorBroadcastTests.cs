using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.Formula.Tests;

public partial class FunctionLibraryTests
{
    [Fact]
    public void Concatenate_ScalarErrorAfterRange_PreservesEarlierCellErrors()
    {
        var sheet = MakeSheet(
            (1, 1, ErrorValue.DivByZero), (1, 2, new TextValue("b")),
            (2, 1, new TextValue("c")), (2, 2, new TextValue("d")));

        var result = _eval.Evaluate("=CONCATENATE(A1:B2,NA())", sheet)
            .Should().BeOfType<RangeValue>().Subject;
        result.Cells[0, 0].Should().Be(ErrorValue.DivByZero);
        result.Cells[0, 1].Should().Be(ErrorValue.NA);
        result.Cells[1, 0].Should().Be(ErrorValue.NA);
        result.Cells[1, 1].Should().Be(ErrorValue.NA);

        var reversed = _eval.Evaluate("=CONCATENATE(NA(),A1:B2)", sheet)
            .Should().BeOfType<RangeValue>().Subject;
        reversed.Cells[0, 0].Should().Be(ErrorValue.NA);
    }

    [Fact]
    public void Concatenate_UnequalRanges_PadsMissingCellsWithErrors()
    {
        var sheet = MakeSheet(
            (1, 1, new TextValue("a")), (1, 2, new TextValue("b")),
            (2, 1, new TextValue("c")), (2, 2, new TextValue("d")),
            (1, 4, new TextValue("x")), (2, 4, new TextValue("y")), (3, 4, new TextValue("z")));

        var result = _eval.Evaluate("=CONCATENATE(A1:B2,D1:D3)", sheet)
            .Should().BeOfType<RangeValue>().Subject;
        result.RowCount.Should().Be(3);
        result.ColCount.Should().Be(2);
        result.Cells[0, 0].Should().Be(new TextValue("ax"));
        result.Cells[0, 1].Should().Be(new TextValue("bx"));
        result.Cells[1, 0].Should().Be(new TextValue("cy"));
        result.Cells[1, 1].Should().Be(new TextValue("dy"));
        result.Cells[2, 0].Should().Be(ErrorValue.NA);
        result.Cells[2, 1].Should().Be(ErrorValue.NA);
    }
}
