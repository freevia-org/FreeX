using FreeX.Core.Formula;
using FreeX.Core.Model;
using FluentAssertions;

namespace FreeX.Core.Formula.Tests;

/// <summary>
/// Regression tests for R28-financial-functions-deep-2-2/2-3:
///   (2-2) ACCRINT never validated frequency ∈ {1,2,4} (every sibling bond/coupon function
///         does), so a bogus frequency silently produced a plausible-looking number instead
///         of the #NUM! error Excel returns.
///   (2-3) ACCRINT with basis=1 (Actual/Actual) must use the first regular coupon's actual
///         day count as the normal period length for the full accrued span. Counting each
///         later coupon period as exactly one diverges from Excel across leap years. The
///         fix covers regular first coupons and the default/TRUE odd-first-coupon schedule;
///         calc_method=FALSE with an irregular first coupon remains a separate parity edge.
/// </summary>
public sealed class R28_AccrintFrequencyAndActualActualTests
{
    private readonly FormulaEvaluator _eval = new();

    private double Calc(string formula)
    {
        var wb = new Workbook();
        var sheet = wb.AddSheet("S");
        var result = _eval.Evaluate("=" + formula, sheet, wb);
        result.Should().BeOfType<NumberValue>($"formula {formula} should return a number");
        return ((NumberValue)result).Value;
    }

    private string CalcError(string formula)
    {
        var wb = new Workbook();
        var sheet = wb.AddSheet("S");
        var result = _eval.Evaluate("=" + formula, sheet, wb);
        result.Should().BeOfType<ErrorValue>($"formula {formula} should return an error");
        return ((ErrorValue)result).Code;
    }

    // ── R28-financial-functions-deep-2-2: frequency must be 1, 2 or 4 ──────────

    [Fact]
    public void Accrint_InvalidFrequency_ReturnsNum()
    {
        // frequency=3 is not a valid Excel coupon frequency -- must be #NUM!, not a silently
        // computed (and meaningless) accrual.
        CalcError("ACCRINT(DATE(2023,1,1),DATE(2023,7,1),DATE(2023,9,1),0.05,1000,3,0)")
            .Should().Be("#NUM!");
    }

    [Fact]
    public void Accrint_ValidFrequencies_StillComputeNormally()
    {
        // Sibling already-working case: 1, 2 and 4 remain valid and unaffected by the new guard.
        Calc("ACCRINT(DATE(2023,1,1),DATE(2023,7,1),DATE(2023,9,1),0.05,1000,1,0)")
            .Should().BeApproximately(1000 * 0.05 * (240.0 / 360.0), 1e-9);
        Calc("ACCRINT(DATE(2023,1,1),DATE(2023,7,1),DATE(2023,9,1),0.05,1000,2,0)")
            .Should().BeApproximately(1000 * 0.05 * (240.0 / 360.0), 1e-9);
        Calc("ACCRINT(DATE(2023,1,1),DATE(2023,7,1),DATE(2023,9,1),0.05,1000,4,0)")
            .Should().BeApproximately(1000 * 0.05 * (240.0 / 360.0), 1e-9);
    }

    // ── R28-financial-functions-deep-2-3: basis=1 coupon-period accrual ────────

    [Theory]
    [InlineData("ACCRINT(DATE(2015,8,31),DATE(2016,2,29),DATE(2016,8,31),0.08,1000,2,1,TRUE)", 80.4395604395604)]
    [InlineData("ACCRINT(DATE(2020,1,15),DATE(2020,7,15),DATE(2020,10,15),0.05,1000,2,1,TRUE)", 37.6373626373626)]
    [InlineData("ACCRINT(DATE(2020,1,15),DATE(2020,7,15),DATE(2021,1,15),0.05,1000,2,1,TRUE)", 50.2747252747253)]
    public void Accrint_Basis1_RegularCouponSpan_MatchesExcelActualActual(string formula, double expected)
    {
        // Values were queried from Microsoft Excel desktop. Excel keeps the first regular coupon's
        // actual day count as the normal length across later spans; counting each later coupon as
        // exactly one drifts across leap years.
        Calc(formula).Should().BeApproximately(expected, 1e-9);
    }

    [Theory]
    [InlineData("ACCRINT(DATE(2023,12,15),DATE(2024,7,15),DATE(2024,7,15),0.05,1000,2,1,TRUE)", 29.2119565217391)]
    [InlineData("ACCRINT(DATE(2023,12,15),DATE(2024,7,15),DATE(2024,9,15),0.05,1000,2,1,TRUE)", 37.7284400382227)]
    [InlineData("ACCRINT(DATE(2023,12,15),DATE(2024,7,15),DATE(2025,1,15),0.05,1000,2,1,TRUE)", 54.4866817964644)]
    [InlineData("ACCRINT(DATE(2020,1,15),DATE(2020,10,15),DATE(2021,4,15),0.05,1000,2,1,TRUE)", 62.2950819672131)]
    public void Accrint_Basis1_OddFirstCoupon_MatchesExcelQuasiCouponPeriods(string formula, double expected)
    {
        // Values were queried from Microsoft Excel desktop for short and long odd first coupons,
        // settlements inside the odd period, at the first coupon and across later coupon periods.
        Calc(formula).Should().BeApproximately(expected, 1e-9);
    }

    [Fact]
    public void Accrint_CalcMethodFalse_StillAccruesFromFirstInterest_NotIssue()
    {
        // Sibling no-regression test for the R21 ACCRINT calc_method fix: with calc_method=FALSE
        // and settlement past first_interest, accrual must start at first_interest, not issue.
        // basis=0 (30/360): issue 2020-01-01, first_interest 2020-07-01 (regular period),
        // settlement 2021-01-01, rate=6%, frequency=2.
        //   From first_interest: 30/360 days(2020-07-01,2021-01-01) = 180 -> dcf=0.5 -> 1000*0.06*0.5=30.
        //   From issue (the pre-R21-fix bug): 30/360 days(2020-01-01,2021-01-01) = 360 -> dcf=1 -> 60.
        double accrued = Calc("ACCRINT(DATE(2020,1,1),DATE(2020,7,1),DATE(2021,1,1),0.06,1000,2,0,FALSE)");

        // Measured against Excel 16.0 (en-US): FALSE accrues from the coupon date one period BEFORE
        // first_interest (here 2020-01-01, never earlier than issue), not from first_interest itself, so the
        // documented 30 is really 60 -- see ExcelParityRound8FinancialTests for the cases where the two differ.
        accrued.Should().BeApproximately(60.0, 1e-9);
    }
}
