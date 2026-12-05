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
    public void Accrint_CalcMethodFalse_RegularFirstCoupon_MatchesIssueBasedAccrual()
    {
        // Measured in Excel 16.0 (en-US): calc_method=FALSE matches TRUE and accrues from issue
        // to settlement for this regular first-coupon schedule.
        // basis=0 (30/360): issue 2020-01-01, first_interest 2020-07-01 (regular period),
        // settlement 2021-01-01, rate=6%, frequency=2.
        //   30/360 days(issue,settlement)=360 -> dcf=1 -> 1000*0.06=60.
        double accrued = Calc("ACCRINT(DATE(2020,1,1),DATE(2020,7,1),DATE(2021,1,1),0.06,1000,2,0,FALSE)");

        accrued.Should().BeApproximately(60.0, 1e-9);
    }

    [Fact]
    public void Accrint_CalcMethodFalse_Basis1SettlementBeforePrecedingCoupon_UsesNegativeCouponFraction()
    {
        // Measured in Excel 16.0 (en-US). FALSE starts at the preceding quarterly coupon date
        // (2020-04-01), even though settlement (2020-03-15) is earlier, so the accrual is negative.
        double accrued = Calc("ACCRINT(DATE(2020,1,1),DATE(2020,7,1),DATE(2020,3,15),0.05,1000,4,1,FALSE)");

        accrued.Should().BeApproximately(-2.3351648351648353, 1e-9);
    }

    [Theory]
    [InlineData(0, 3.8888888888888884)]
    [InlineData(2, 3.8888888888888897)]
    [InlineData(3, 3.8356164383561655)]
    [InlineData(4, 3.8888888888888884)]
    public void Accrint_CalcMethodFalse_LongFirstCouponSettlingBeforeQuasiCouponDate_AccruesFromIssue(int basis, double expected)
    {
        // Measured in Excel 16.0 (en-US). The first coupon is a long odd period: issue is
        // 2024-02-01, first_interest is 2024-09-01, and the preceding quasi-coupon date is
        // 2024-03-01. A settlement before that quasi-coupon date still accrues from issue;
        // it must not produce a negative amount from 2024-03-01 to settlement.
        double accrued = Calc($"ACCRINT(DATE(2024,2,1),DATE(2024,9,1),DATE(2024,2,15),0.1,1000,2,{basis},FALSE)");

        accrued.Should().BeApproximately(expected, 1e-9);
    }

    [Fact]
    public void Accrint_CalcMethodFalse_LongFirstCouponSettlingAfterFirstInterest_StillAccruesFromIssue()
    {
        // Excel 16.0 (en-US) returns the same issue-to-settlement accrual as calc_method=TRUE
        // for this odd long first coupon, even after settlement passes first_interest.
        double accrued = Calc("ACCRINT(DATE(2024,2,1),DATE(2024,9,1),DATE(2024,9,15),0.1,1000,2,0,FALSE)");

        accrued.Should().BeApproximately(62.22222222222222, 1e-9);
    }
}
