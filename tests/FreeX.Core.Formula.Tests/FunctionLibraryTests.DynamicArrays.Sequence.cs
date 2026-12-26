using FreeX.Core.Formula;
using FreeX.Core.Model;
using FluentAssertions;

namespace FreeX.Core.Formula.Tests;

public partial class FunctionLibraryTests
{
    [Theory]
    [InlineData("=SEQUENCE(D1)")]
    [InlineData("=SEQUENCE(2,D1)")]
    [InlineData("=SEQUENCE(D1:D1)")]
    [InlineData("=SEQUENCE(2,D1:D1)")]
    public void Sequence_ExplicitBlankDimensionReturnsCalc(string formula)
    {
        _eval.Evaluate(formula, MakeSheet()).Should().Be(ErrorValue.Calc);
    }

    [Theory]
    [InlineData("=SEQUENCE(2,2,D1,D1)")]
    [InlineData("=SEQUENCE(2,2,D1:D1,D1:D1)")]
    public void Sequence_ExplicitBlankStartAndStepAreZero(string formula)
    {
        var result = _eval.Evaluate(formula, MakeSheet()).Should().BeOfType<RangeValue>().Subject;
        result.Cells[0, 0].Should().Be(new NumberValue(0));
        result.Cells[1, 1].Should().Be(new NumberValue(0));
    }

    [Fact]
    public void Sequence_3Rows_ReturnsColumnVector()
    {
        var result = _eval.Evaluate("=SEQUENCE(3)", MakeSheet());
        result.Should().BeOfType<RangeValue>();
        var rv = (RangeValue)result;
        rv.RowCount.Should().Be(3);
        rv.ColCount.Should().Be(1);
        rv.Cells[0, 0].Should().Be(new NumberValue(1));
        rv.Cells[1, 0].Should().Be(new NumberValue(2));
        rv.Cells[2, 0].Should().Be(new NumberValue(3));
    }

    [Fact]
    public void Sequence_2x3_ReturnsMatrix()
    {
        var result = _eval.Evaluate("=SEQUENCE(2,3)", MakeSheet());
        var rv = (RangeValue)result;
        rv.RowCount.Should().Be(2);
        rv.ColCount.Should().Be(3);
        rv.Cells[0, 0].Should().Be(new NumberValue(1));
        rv.Cells[0, 2].Should().Be(new NumberValue(3));
        rv.Cells[1, 0].Should().Be(new NumberValue(4));
    }

    [Fact]
    public void Sequence_BlankLeadingArguments_UseExcelDefaults()
    {
        var cols = _eval.Evaluate("=SEQUENCE(,2)", MakeSheet()).Should().BeOfType<RangeValue>().Subject;
        cols.RowCount.Should().Be(1);
        cols.ColCount.Should().Be(2);
        cols.Cells[0, 0].Should().Be(new NumberValue(1));
        cols.Cells[0, 1].Should().Be(new NumberValue(2));

        var start = _eval.Evaluate("=SEQUENCE(,,5)", MakeSheet()).Should().BeOfType<RangeValue>().Subject;
        start.RowCount.Should().Be(1);
        start.ColCount.Should().Be(1);
        start.Cells[0, 0].Should().Be(new NumberValue(5));

        var step = _eval.Evaluate("=SEQUENCE(,,,2)", MakeSheet()).Should().BeOfType<RangeValue>().Subject;
        step.RowCount.Should().Be(1);
        step.ColCount.Should().Be(1);
        step.Cells[0, 0].Should().Be(new NumberValue(1));
    }

    [Fact]
    public void Sequence_WithStartAndStep_CountsByTwos()
    {
        var result = _eval.Evaluate("=SEQUENCE(4,1,0,2)", MakeSheet());
        var rv = (RangeValue)result;
        rv.Cells[0, 0].Should().Be(new NumberValue(0));
        rv.Cells[1, 0].Should().Be(new NumberValue(2));
        rv.Cells[2, 0].Should().Be(new NumberValue(4));
        rv.Cells[3, 0].Should().Be(new NumberValue(6));
    }

    [Fact]
    public void Sequence_RowsColsOverMaterializedRangeCap_ReturnsValueError()
    {
        // R127: rows*cols must be checked against FormulaSafetyLimits.MaxMaterializedRangeCells
        // (16,777,216), not a stale hardcoded 1,000,000 -- see
        // R127_DynamicArrayGenerationCapMatchesSharedLimitTests for the corrected boundary.
        _eval.Evaluate("=SEQUENCE(100000000,1)", MakeSheet()).Should().Be(ErrorValue.Value,
            "rows×cols far beyond the shared materialized-range cap must still return #VALUE! rather than allocating a massive array");
    }

    [Fact]
    public void Sequence_1000By1001_NowUnderRaisedCap_ReturnsMatrix()
    {
        // R127: SEQUENCE(1000,1001) = 1,001,000 cells, which is over the OLD stale 1,000,000
        // hardcoded cap this function used to enforce independently of FormulaSafetyLimits, but
        // comfortably under the real shared MaxMaterializedRangeCells (16,777,216). This used to
        // wrongly return #VALUE! -- see R127_DynamicArrayGenerationCapMatchesSharedLimitTests.
        var result = _eval.Evaluate("=SEQUENCE(1000,1001)", MakeSheet());
        var rv = result.Should().BeOfType<RangeValue>().Subject;
        rv.RowCount.Should().Be(1000);
        rv.ColCount.Should().Be(1001);
    }

    [Fact]
    public void Sequence_AcceptsSpilledScalarControlArguments()
    {
        // Measured against Excel 16.0 (en-US): an array argument (even a 1x1 spill) is lifted element by element
        // and each element's sequence contributes only its first value, so this is the single value 5 -- not
        // the 2x3 sequence a scalar reading of the arguments would give.
        var result = _eval.Evaluate("=SEQUENCE(SEQUENCE(1,,2),SEQUENCE(1,,3),SEQUENCE(1,,5),SEQUENCE(1,,2))", MakeSheet());

        (result is RangeValue single ? single.Cells[0, 0] : result).Should().Be(new NumberValue(5));
        var explicitScalars = _eval.Evaluate("=SEQUENCE(2,3,5,2)", MakeSheet()).Should().BeOfType<RangeValue>().Subject;
        explicitScalars.RowCount.Should().Be(2);
        explicitScalars.ColCount.Should().Be(3);
        explicitScalars.Cells[1, 2].Should().Be(new NumberValue(15));
    }

    [Fact]
    public void Sequence_NonFiniteRows_ReturnsValueError()
    {
        var sheet = MakeSheet((1, 1, new TextValue("1E309")));
        _eval.Evaluate("=SEQUENCE(A1)", sheet).Should().Be(ErrorValue.Value);
    }

    [Fact]
    public void Sequence_HugeFiniteDimensions_ReturnsValueError()
    {
        _eval.Evaluate("=SEQUENCE(2147483648)", MakeSheet()).Should().Be(ErrorValue.Value);
        _eval.Evaluate("=SEQUENCE(1,2147483648)", MakeSheet()).Should().Be(ErrorValue.Value);
        _eval.Evaluate("=SEQUENCE(-2147483648)", MakeSheet()).Should().Be(ErrorValue.Value);
        _eval.Evaluate("=SEQUENCE(1,-2147483648)", MakeSheet()).Should().Be(ErrorValue.Value);
    }

    [Fact]
    public void Sequence_NonFiniteStart_ReturnsValueError()
    {
        var sheet = MakeSheet((1, 1, new TextValue("1E309")));
        _eval.Evaluate("=SEQUENCE(1,1,A1)", sheet).Should().Be(ErrorValue.Value);
    }

    [Fact]
    public void Sequence_NonFiniteStep_ReturnsValueError()
    {
        var sheet = MakeSheet((1, 1, new TextValue("1E309")));
        _eval.Evaluate("=SEQUENCE(1,1,1,A1)", sheet).Should().Be(ErrorValue.Value);
    }

    [Fact]
    public void Sequence_OverflowingGeneratedValue_ReturnsNumError()
    {
        _eval.Evaluate("=SEQUENCE(1,2,1E308,1E308)", MakeSheet()).Should().Be(ErrorValue.Num);
    }

    [Fact] public void Sequence_ColumnsError_PropagatesError() =>
        _eval.Evaluate("=SEQUENCE(2,NA())", MakeSheet()).Should().Be(ErrorValue.NA);

    [Fact] public void Sequence_StartError_PropagatesError() =>
        _eval.Evaluate("=SEQUENCE(2,1,NA())", MakeSheet()).Should().Be(ErrorValue.NA);

    [Fact] public void Sequence_StepError_PropagatesError() =>
        _eval.Evaluate("=SEQUENCE(2,1,1,NA())", MakeSheet()).Should().Be(ErrorValue.NA);
}
