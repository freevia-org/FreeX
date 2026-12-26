using FluentAssertions;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Formula.Tests;

public sealed class FinancialDateTruncationTests
{
    [Theory]
    [InlineData("TBILLPRICE(45000.1,45030.9,0.05)", 99.5833333333333)]
    [InlineData("TBILLYIELD(45000.1,45030.9,95)", 0.631578947368421)]
    [InlineData("TBILLEQ(45000.1,45030.9,0.05)", 18.25 / 358.5)]
    [InlineData("ACCRINTM(45000.1,45030.9,0.05,1000,3)", 1500.0 / 365)]
    public void FractionalDates_MatchExcelMeasuredValues(string formula, double expected)
    {
        foreach (var uses1904 in new[] { false, true })
        {
            var workbook = new Workbook { Uses1904DateSystem = uses1904 };
            var sheet = workbook.AddSheet("S");
            new FormulaEvaluator().Evaluate("=" + formula, sheet, workbook)
                .Should().BeOfType<NumberValue>().Subject.Value.Should().BeApproximately(expected, 1e-10);
        }
    }

    [Theory]
    [InlineData("TBILLPRICE(@s,@m,0.05)")]
    [InlineData("TBILLYIELD(@s,@m,95)")]
    [InlineData("TBILLEQ(@s,@m,0.05)")]
    [InlineData("PRICE(@s,@m,0.05,0.06,100,2,3)")]
    [InlineData("YIELD(@s,@m,0.05,95,100,2,3)")]
    [InlineData("PRICEDISC(@s,@m,0.05,100,3)")]
    [InlineData("YIELDDISC(@s,@m,95,100,3)")]
    [InlineData("PRICEMAT(@s,@m,@i,0.05,0.06,3)")]
    [InlineData("YIELDMAT(@s,@m,@i,0.05,95,3)")]
    [InlineData("DURATION(@s,@m,0.05,0.06,2,3)")]
    [InlineData("MDURATION(@s,@m,0.05,0.06,2,3)")]
    [InlineData("DISC(@s,@m,95,100,3)")]
    [InlineData("INTRATE(@s,@m,95,100,3)")]
    [InlineData("RECEIVED(@s,@m,95,0.05,3)")]
    [InlineData("ACCRINT(@i,@f,@s,0.05,1000,2,3)")]
    [InlineData("ACCRINTM(@i,@s,0.05,1000,3)")]
    [InlineData("COUPDAYS(@s,@m,2,3)")]
    [InlineData("COUPDAYBS(@s,@m,2,3)")]
    [InlineData("COUPDAYSNC(@s,@m,2,3)")]
    [InlineData("COUPNCD(@s,@m,2,3)")]
    [InlineData("COUPPCD(@s,@m,2,3)")]
    [InlineData("COUPNUM(@s,@m,2,3)")]
    [InlineData("ODDFPRICE(@s,@m,@i,@f,0.05,0.06,100,2,3)")]
    [InlineData("ODDFYIELD(@s,@m,@i,@f,0.05,95,100,2,3)")]
    [InlineData("ODDLPRICE(@s,@m,@i,0.05,0.06,100,2,3)")]
    [InlineData("ODDLYIELD(@s,@m,@i,0.05,95,100,2,3)")]
    [InlineData("AMORLINC(10000,@i,@s,1000,0,0.1,3)")]
    [InlineData("AMORDEGRC(10000,@i,@s,1000,0,0.1,3)")]
    public void FinancialDates_IgnoreTimeOfDay(string template)
    {
        foreach (var uses1904 in new[] { false, true })
        {
            var workbook = new Workbook { Uses1904DateSystem = uses1904 };
            var sheet = workbook.AddSheet("S");
            var evaluator = new FormulaEvaluator();
            string Expand(bool fractional) => "=" + template
                .Replace("@s", "DATE(2024,3,15)" + (fractional ? "+0.1" : ""))
                .Replace("@m", "DATE(2024,9,30)" + (fractional ? "+0.9" : ""))
                .Replace("@i", "DATE(2024,1,31)" + (fractional ? "+0.8" : ""))
                .Replace("@f", "DATE(2024,7,31)" + (fractional ? "+0.7" : ""));
            var expected = evaluator.Evaluate(Expand(false), sheet, workbook)
                .Should().BeOfType<NumberValue>(template).Subject.Value;
            evaluator.Evaluate(Expand(true), sheet, workbook).Should().BeOfType<NumberValue>(template)
                .Subject.Value.Should().BeApproximately(expected, 1e-10, template);
        }
    }

    [Theory]
    [InlineData("TBILLPRICE(45000.1,45000.9,0.05)")]
    [InlineData("TBILLYIELD(45000.1,45000.9,95)")]
    [InlineData("TBILLEQ(45000.1,45000.9,0.05)")]
    [InlineData("ACCRINTM(45000.1,45000.9,0.05,1000,3)")]
    public void SameDayDates_DoNotPassOrderingChecks(string formula)
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("S");
        new FormulaEvaluator().Evaluate("=" + formula, sheet, workbook).Should().Be(ErrorValue.Num);
    }

    [Theory]
    [InlineData(false, 59, 60)]
    [InlineData(false, 60, 61)]
    [InlineData(false, 59, 61)]
    [InlineData(true, 59, 60)]
    [InlineData(true, 60, 61)]
    [InlineData(true, 59, 61)]
    public void TreasuryBills_CountWholeSerialDaysAcrossPhantomLeapDay(bool uses1904, int start, int end)
    {
        var workbook = new Workbook { Uses1904DateSystem = uses1904 };
        var sheet = workbook.AddSheet("S");
        var result = new FormulaEvaluator().Evaluate($"=TBILLPRICE({start}+0.5,{end}+0.5,0.05)", sheet, workbook);
        result.Should().BeOfType<NumberValue>().Subject.Value.Should()
            .BeApproximately(100 * (1 - 0.05 * (end - start) / 360), 1e-10);
    }
}
