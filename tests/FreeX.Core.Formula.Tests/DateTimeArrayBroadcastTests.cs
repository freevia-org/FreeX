using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.Formula.Tests;

public partial class FunctionLibraryTests
{
    [Fact]
    public void Date_CrossBroadcastsRowsAndColumnsAndPadsMissingCells()
    {
        var sheet = MakeSheet(
            (1, 1, new NumberValue(2024)), (2, 1, new NumberValue(2025)),
            (1, 2, new NumberValue(1)), (1, 3, new NumberValue(2)),
            (1, 4, new NumberValue(3)), (2, 4, new NumberValue(4)), (3, 4, new NumberValue(5)));

        var cross = _eval.Evaluate("=DATE(A1:A2,B1:C1,1)", sheet).Should().BeOfType<RangeValue>().Subject;
        cross.RowCount.Should().Be(2);
        cross.ColCount.Should().Be(2);
        cross.Cells[0, 0].Should().Be(new NumberValue(new DateTime(2024, 1, 1).ToOADate()));
        cross.Cells[0, 1].Should().Be(new NumberValue(new DateTime(2024, 2, 1).ToOADate()));
        cross.Cells[1, 1].Should().Be(new NumberValue(new DateTime(2025, 2, 1).ToOADate()));

        var padded = _eval.Evaluate("=DATE(A1:A2,D1:D3,1)", sheet).Should().BeOfType<RangeValue>().Subject;
        padded.RowCount.Should().Be(3);
        padded.Cells[2, 0].Should().Be(ErrorValue.NA);
    }

    [Fact]
    public void TimeAndDate_ArrayErrorsAndCoercion_AreHandledPerCellInArgumentOrder()
    {
        var sheet = MakeSheet(
            (1, 1, ErrorValue.DivByZero), (2, 1, new NumberValue(2024)),
            (1, 2, new NumberValue(1)), (2, 2, new TextValue("foo")), (3, 2, new NumberValue(2)));

        var date = _eval.Evaluate("=DATE(A1:A2,NA(),1)", sheet).Should().BeOfType<RangeValue>().Subject;
        date.Cells[0, 0].Should().Be(ErrorValue.DivByZero);
        date.Cells[1, 0].Should().Be(ErrorValue.NA);
        _eval.Evaluate("=DATE(\"foo\",NA(),1)", sheet).Should().Be(ErrorValue.Value);
        var time = _eval.Evaluate("=TIME(1,B1:B3,0)", sheet).Should().BeOfType<RangeValue>().Subject;
        ((NumberValue)time.Cells[0, 0]).Value.Should().BeApproximately(61 / 1440.0, 1e-12);
        time.Cells[1, 0].Should().Be(ErrorValue.Value);
        ((NumberValue)time.Cells[2, 0]).Value.Should().BeApproximately(62 / 1440.0, 1e-12);
    }
}
