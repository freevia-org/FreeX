using FreeX.Core.Model;

namespace FreeX.Core.Formula;

public static partial class BuiltInFunctions
{
    // -- Treasury bill helpers --------------------------------------------

    private static ScalarValue Tbilleq(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (FirstError(args) is { } e) return e;
        return MapTernaryTextArgs(args[0], args[1], args[2], (s, m, d) => TbilleqScalar(s, m, d, ctx.Uses1904DateSystem));
    }

    private static ScalarValue TbilleqScalar(ScalarValue settlementValue, ScalarValue maturityValue, ScalarValue discountValue, bool uses1904DateSystem)
    {
        double settlement = ToNumber(settlementValue);
        double maturity = ToNumber(maturityValue);
        double discount = ToNumber(discountValue);
        if (!double.IsFinite(settlement) || !double.IsFinite(maturity) || !double.IsFinite(discount))
            return ErrorValue.Num;
        if (discount <= 0) return ErrorValue.Num;
        if (!TryGetFinancialDate(settlement, out DateTime sd, uses1904DateSystem) ||
            !TryGetFinancialDate(maturity, out DateTime md, uses1904DateSystem)) return ErrorValue.Num;
        // Serial subtraction includes Excel's fictitious 1900-02-29.
        double dsm = Math.Floor(maturity) - Math.Floor(settlement);
        // A treasury bill runs at most one CALENDAR year (maturity up to settlement + 1 year, 366 days in a leap year).
        if (dsm <= 0 || (sd.Year < 9999 && md > sd.AddYears(1))) return ErrorValue.Num;
        if (dsm <= 182)
        {
            double denominator = 360 - discount * dsm;
            // Excel returns zero for a zero bill price and rejects a negative price.
            if (denominator < 0) return ErrorValue.Num;
            if (denominator == 0) return new NumberValue(0);
            return NumberResult((365 * discount) / denominator);
        }

        // 182 < DSM <= 365: Excel's documented bond-equivalent-yield quadratic.
        // P = TBILLPRICE(settlement, maturity, discount); M = DSM.
        // BEY = (-2*(M/365) + sqrt((M/365)^2 - (2*M/365-1)*(1-100/P)) * 2) / (2*M/365 - 1)
        double price = 100 * (1 - discount * dsm / 360.0);
        double y = dsm / 365.0;
        double a = 2 * y - 1;
        double radicand = y * y - a * (1 - 100 / price);
        if (price <= 0 || radicand < 0 || a == 0) return ErrorValue.Num;
        return NumberResult((-2 * y + 2 * Math.Sqrt(radicand)) / a);
    }

    private static ScalarValue Tbillprice(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (FirstError(args) is { } e) return e;
        return MapTernaryTextArgs(args[0], args[1], args[2], (s, m, d) => TbillpriceScalar(s, m, d, ctx.Uses1904DateSystem));
    }

    private static ScalarValue TbillpriceScalar(ScalarValue settlementValue, ScalarValue maturityValue, ScalarValue discountValue, bool uses1904DateSystem)
    {
        double settlement = ToNumber(settlementValue);
        double maturity = ToNumber(maturityValue);
        double discount = ToNumber(discountValue);
        if (!double.IsFinite(settlement) || !double.IsFinite(maturity) || !double.IsFinite(discount))
            return ErrorValue.Num;
        if (discount <= 0) return ErrorValue.Num;
        if (!TryGetFinancialDate(settlement, out DateTime sd, uses1904DateSystem) ||
            !TryGetFinancialDate(maturity, out DateTime md, uses1904DateSystem)) return ErrorValue.Num;
        double dsm = Math.Floor(maturity) - Math.Floor(settlement);
        // A treasury bill runs at most one CALENDAR year (maturity up to settlement + 1 year, 366 days in a leap year).
        if (dsm <= 0 || (sd.Year < 9999 && md > sd.AddYears(1))) return ErrorValue.Num;
        double price = 100 * (1 - discount * dsm / 360.0);
        return price < 0 ? ErrorValue.Num : NumberResult(price);
    }

    private static ScalarValue Tbillyield(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (FirstError(args) is { } e) return e;
        return MapTernaryTextArgs(args[0], args[1], args[2], (s, m, p) => TbillyieldScalar(s, m, p, ctx.Uses1904DateSystem));
    }

    private static ScalarValue TbillyieldScalar(ScalarValue settlementValue, ScalarValue maturityValue, ScalarValue priceValue, bool uses1904DateSystem)
    {
        double settlement = ToNumber(settlementValue);
        double maturity = ToNumber(maturityValue);
        double pr = ToNumber(priceValue);
        if (!double.IsFinite(settlement) || !double.IsFinite(maturity) || !double.IsFinite(pr))
            return ErrorValue.Num;
        if (pr <= 0) return ErrorValue.Num;
        if (!TryGetFinancialDate(settlement, out DateTime sd, uses1904DateSystem) ||
            !TryGetFinancialDate(maturity, out DateTime md, uses1904DateSystem)) return ErrorValue.Num;
        double dsm = Math.Floor(maturity) - Math.Floor(settlement);
        // A treasury bill runs at most one CALENDAR year (maturity up to settlement + 1 year, 366 days in a leap year).
        if (dsm <= 0 || (sd.Year < 9999 && md > sd.AddYears(1))) return ErrorValue.Num;
        return NumberResult((100 - pr) / pr * 360.0 / dsm);
    }
}
