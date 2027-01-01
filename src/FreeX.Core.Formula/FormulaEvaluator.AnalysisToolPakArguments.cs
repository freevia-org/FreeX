using FreeX.Core.Model;

namespace FreeX.Core.Formula;

public sealed partial class FormulaEvaluator
{
    // The functions Excel took over from the Analysis ToolPak add-in (EFFECT, EDATE, ERF, COUPDAYS,
    // the base conversions, the IM* functions...) take each of their scalar arguments as a value
    // and refuse a reference to more than one cell: =EFFECT(A1:A2,4) is #VALUE! in Excel, where
    // most built-in functions give one result per cell. A computed array is still taken item by
    // item (=EFFECT(A1:A2/100,4) and =EFFECT({0.1;0.2},4) give two results), and so is a single
    // cell. The exceptions are the arguments that take a list of values, listed here by position.
    private static readonly Dictionary<string, int[]> AnalysisToolPakFunctions = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ACCRINT"] = [], ["ACCRINTM"] = [], ["AMORDEGRC"] = [], ["AMORLINC"] = [],
        ["BESSELI"] = [], ["BESSELJ"] = [], ["BESSELK"] = [], ["BESSELY"] = [],
        ["BIN2DEC"] = [], ["BIN2HEX"] = [], ["BIN2OCT"] = [],
        ["COMPLEX"] = [], ["CONVERT"] = [],
        ["COUPDAYBS"] = [], ["COUPDAYS"] = [], ["COUPDAYSNC"] = [], ["COUPNCD"] = [], ["COUPNUM"] = [], ["COUPPCD"] = [],
        ["CUMIPMT"] = [], ["CUMPRINC"] = [],
        ["DEC2BIN"] = [], ["DEC2HEX"] = [], ["DEC2OCT"] = [],
        ["DELTA"] = [], ["DISC"] = [], ["DOLLARDE"] = [], ["DOLLARFR"] = [], ["DURATION"] = [],
        ["EDATE"] = [], ["EFFECT"] = [], ["EOMONTH"] = [],
        ["ERF"] = [], ["ERF.PRECISE"] = [], ["ERFC"] = [], ["ERFC.PRECISE"] = [],
        ["FACTDOUBLE"] = [], ["FVSCHEDULE"] = [1], ["GESTEP"] = [],
        ["HEX2BIN"] = [], ["HEX2DEC"] = [], ["HEX2OCT"] = [],
        ["IMABS"] = [], ["IMAGINARY"] = [], ["IMARGUMENT"] = [], ["IMCONJUGATE"] = [], ["IMCOS"] = [], ["IMCOSH"] = [],
        ["IMCOT"] = [], ["IMCSC"] = [], ["IMCSCH"] = [], ["IMDIV"] = [], ["IMEXP"] = [], ["IMLN"] = [], ["IMLOG10"] = [],
        ["IMLOG2"] = [], ["IMPOWER"] = [], ["IMREAL"] = [], ["IMSEC"] = [], ["IMSECH"] = [], ["IMSIN"] = [], ["IMSINH"] = [],
        ["IMSQRT"] = [], ["IMSUB"] = [], ["IMTAN"] = [],
        ["INTRATE"] = [], ["ISEVEN"] = [], ["ISODD"] = [],
        ["MDURATION"] = [], ["MROUND"] = [],
        ["NETWORKDAYS"] = [2], ["NETWORKDAYS.INTL"] = [2, 3], ["NOMINAL"] = [],
        ["OCT2BIN"] = [], ["OCT2DEC"] = [], ["OCT2HEX"] = [],
        ["ODDFPRICE"] = [], ["ODDFYIELD"] = [], ["ODDLPRICE"] = [], ["ODDLYIELD"] = [],
        ["PRICE"] = [], ["PRICEDISC"] = [], ["PRICEMAT"] = [],
        ["QUOTIENT"] = [], ["RANDBETWEEN"] = [], ["RECEIVED"] = [],
        ["SERIESSUM"] = [3], ["SQRTPI"] = [],
        ["TBILLEQ"] = [], ["TBILLPRICE"] = [], ["TBILLYIELD"] = [],
        ["WEEKNUM"] = [], ["WORKDAY"] = [2], ["WORKDAY.INTL"] = [2, 3],
        ["XIRR"] = [0, 1], ["XNPV"] = [1, 2],
        ["YEARFRAC"] = [], ["YIELD"] = [], ["YIELDDISC"] = [], ["YIELDMAT"] = [],
    };

    private static bool PassesMultiCellReferenceToAnalysisToolPakValue(string functionName, List<ScalarValue> arguments)
    {
        if (!AnalysisToolPakFunctions.TryGetValue(functionName, out var listArguments))
            return false;

        for (var i = 0; i < arguments.Count; i++)
        {
            if (arguments[i] is RangeValue { IsSheetReference: true } reference &&
                (reference.RowCount > 1 || reference.ColCount > 1) &&
                Array.IndexOf(listArguments, i) < 0)
                return true;
        }

        return false;
    }
}
