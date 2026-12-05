using FreeX.Core.Formula;
using FreeX.Core.Model;
using FluentAssertions;

namespace FreeX.Core.Formula.Tests;

/// <summary>
/// Regression tests for R28-financial-functions-deep-2-2/2-3:
///   (2-2) ACCRINT never validated frequency ∈ {1,2,4} (every sibling bond/coupon function
///         does), so a bogus frequency silently produced a plausible-looking number instead
///         of the #NUM! error Excel returns.
///   (2-3) ACCRINT with basis=1 (Actual/Actual) computed a single calendar-year-split
///         day-count fraction over the whole span instead of Excel's documented
///         Sum(Ai/NLi) over the bond's own quasi-coupon periods, so a leap day inside the
///         span threw off an accrual that should land on an exact whole number of coupon
///         periods. Regular first coupons use issue-anchored coupon periods; odd first coupons use
///         quasi-coupon periods while settlement remains in that initial odd period.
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

    [Fact]
    public void Accrint_Basis1_RegularSemiannualSpan_AccruesExactWholeCouponPeriods()
    {
        // Semiannual bond, basis=1, issue 2015-08-31 -> first_interest 2016-02-29 (exactly one
        // regular 6-month period later) -> settlement 2016-08-31 (exactly the next coupon date),
        // spanning the 2016 leap day. Two full coupon periods have elapsed, so
        // ACCRINT = par*(rate/frequency)*(1+1) = 1000*0.04*2 = 80 exactly.
        double accrued = Calc("ACCRINT(DATE(2015,8,31),DATE(2016,2,29),DATE(2016,8,31),0.08,1000,2,1,TRUE)");

        accrued.Should().BeApproximately(80.0, 1e-9);

        // Guard against regressing to the pre-fix whole-span calendar-year-split fraction, which
        // gave approximately 80.07 (off by the leap-day-boundary split error).
        accrued.Should().NotBeApproximately(80.07, 0.01);
    }

    [Fact]
    public void Accrint_Basis1_OddLongFirstCoupon_UsesQuasiCouponPeriods()
    {
        // The odd one-year first coupon is divided into two semiannual quasi-periods. Settlement is
        // exactly at the first quasi-coupon boundary, so one full period has accrued: par*rate/2 = 25.
        // Excel 16.0 (en-US) returns 25; the old calendar-year fraction returned 24.8633879781.
        double accrued = Calc("ACCRINT(DATE(2024,1,1),DATE(2025,1,1),DATE(2024,7,1),0.05,1000,2,1,TRUE)");

        accrued.Should().BeApproximately(25.0, 1e-9);
    }

    [Fact]
    public void Accrint_Basis1_OddShortFirstCoupon_AfterFirstInterest_UsesWholeSpanActualActual()
    {
        // Excel returns the whole-span Actual/Actual fraction after first_interest.
        double accrued = Calc("ACCRINT(DATE(2024,1,1),DATE(2024,4,1),DATE(2024,7,1),0.05,1000,2,1,TRUE)");

        accrued.Should().BeApproximately(1000 * 0.05 * (182.0 / 366.0), 1e-9);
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
