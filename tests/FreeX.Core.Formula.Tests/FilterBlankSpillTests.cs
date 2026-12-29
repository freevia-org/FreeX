using FreeX.Core.Model;
using FluentAssertions;

namespace FreeX.Core.Formula.Tests;

public partial class FunctionLibraryTests
{
    [Fact]
    public void Filter_SelectedRows_MaterializesBlankCellsAsZeroWithoutChangingTextOrErrors()
    {
        var sheet = MakeSheet(
            (1, 2, new TextValue("")),
            (1, 3, new BoolValue(true)),
            (2, 1, new NumberValue(12)),
            (2, 2, ErrorValue.NA),
            (2, 3, new BoolValue(true)),
            (3, 1, new NumberValue(99)),
            (3, 3, new BoolValue(false)));

        var result = _eval.Evaluate("=FILTER(A1:B3,C1:C3)", sheet)
            .Should().BeOfType<RangeValue>().Subject;

        result.RowCount.Should().Be(2);
        result.ColCount.Should().Be(2);
        result.Cells[0, 0].Should().Be(new NumberValue(0));
        result.Cells[0, 1].Should().Be(new TextValue(""));
        result.Cells[1, 0].Should().Be(new NumberValue(12));
        result.Cells[1, 1].Should().Be(ErrorValue.NA);
    }

    [Fact]
    public void Filter_SelectedColumns_MaterializesBlankCellsAsZero()
    {
        var sheet = MakeSheet(
            (1, 3, new NumberValue(7)),
            (2, 1, new NumberValue(4)),
            (2, 3, new NumberValue(8)),
            (3, 1, new BoolValue(true)),
            (3, 2, new BoolValue(false)),
            (3, 3, new BoolValue(true)));

        var result = _eval.Evaluate("=FILTER(A1:C2,A3:C3)", sheet)
            .Should().BeOfType<RangeValue>().Subject;

        result.RowCount.Should().Be(2);
        result.ColCount.Should().Be(2);
        result.Cells[0, 0].Should().Be(new NumberValue(0));
        result.Cells[0, 1].Should().Be(new NumberValue(7));
        result.Cells[1, 0].Should().Be(new NumberValue(4));
        result.Cells[1, 1].Should().Be(new NumberValue(8));
    }
}
