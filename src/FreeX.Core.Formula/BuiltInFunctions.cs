using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.XPath;
using FreeX.Core.Model;

namespace FreeX.Core.Formula;

/// <summary>
/// Registry of built-in spreadsheet functions.
/// Phase 1 provides the 16 most essential functions per the build plan.
/// </summary>
public static partial class BuiltInFunctions
{
    /// <summary>
    /// Delegate type for a built-in function.
    /// Receives evaluated arguments and a context for resolving ranges.
    /// </summary>
    public delegate ScalarValue FormulaFunction(IReadOnlyList<ScalarValue> args, IEvalContext ctx);

    private static readonly Dictionary<string, (FormulaFunction Func, int MinArgs, int MaxArgs)> Functions = new()
    {
        // ── Existing Phase-1 functions ──────────────────────────────────────
        ["SUM"]         = (Sum, 1, 255),
        ["AVERAGE"]     = (Average, 1, 255),
        ["AVERAGEA"]    = (AverageA, 1, 255),
        ["MIN"]         = (Min, 1, 255),
        ["MINA"]        = (MinA, 1, 255),
        ["MAX"]         = (Max, 1, 255),
        ["MAXA"]        = (MaxA, 1, 255),
        ["COUNT"]       = (Count, 1, 255),
        ["COUNTA"]      = (CountA, 1, 255),
        ["IF"]          = (If, 2, 3),
        ["AND"]         = (And, 1, 255),
        ["OR"]          = (Or, 1, 255),
        ["NOT"]         = (Not, 1, 1),
        ["ROUND"]       = (Round, 2, 2),
        ["ABS"]         = (Abs, 1, 1),
        ["CONCAT"]      = (Concat, 1, 255),
        ["LEN"]         = (Len, 1, 1),
        ["LENB"]        = (LenB, 1, 1),
        ["LEFT"]        = (Left, 1, 2),
        ["LEFTB"]       = (LeftB, 1, 2),
        ["RIGHT"]       = (Right, 1, 2),
        ["RIGHTB"]      = (RightB, 1, 2),
        ["NOW"]         = (Now, 0, 0),
        ["TODAY"]       = (Today, 0, 0),
        ["RAND"]        = (Rand, 0, 0),

        // ── Phase 4.2: Error handling ────────────────────────────────────────
        ["IFERROR"]     = (IfError, 2, 2),
        ["IFNA"]        = (IfNa, 2, 2),
        ["NA"]          = (NaFunc, 0, 0),

        // ── Phase 4.2: Lookup ────────────────────────────────────────────────
        ["VLOOKUP"]     = (Vlookup, 3, 4),
        ["HLOOKUP"]     = (Hlookup, 3, 4),
        ["INDEX"]       = (Index, 2, 4),
        ["MATCH"]       = (Match, 2, 3),
        ["XMATCH"]      = (Xmatch, 2, 4),

        // ── Phase 4.2: Conditional aggregation ──────────────────────────────
        ["SUMIF"]       = (Sumif, 2, 3),
        ["COUNTIF"]     = (Countif, 2, 2),
        ["AVERAGEIF"]   = (Averageif, 2, 3),

        // ── Phase 4.2: Text ──────────────────────────────────────────────────
        ["TEXT"]        = (TextFunc, 2, 2),
        ["TRIM"]        = (Trim, 1, 1),
        ["UPPER"]       = (Upper, 1, 1),
        ["LOWER"]       = (Lower, 1, 1),
        ["PROPER"]      = (Proper, 1, 1),
        ["ARABIC"]      = (Arabic, 1, 1),
        ["SUBSTITUTE"]  = (Substitute, 3, 4),
        ["FIND"]        = (Find, 2, 3),
        ["FINDB"]       = (FindB, 2, 3),
        ["SEARCH"]      = (Search, 2, 3),
        ["SEARCHB"]     = (SearchB, 2, 3),
        ["MID"]         = (Mid, 3, 3),
        ["MIDB"]        = (MidB, 3, 3),
        ["REPT"]        = (Rept, 2, 2),
        ["ROMAN"]       = (Roman, 1, 2),
        ["VALUE"]       = (ValueFunc, 1, 1),

        // ── Phase 4.2: Date & time ───────────────────────────────────────────
        ["DATE"]        = (Date, 3, 3),
        ["YEAR"]        = (Year, 1, 1),
        ["MONTH"]       = (Month, 1, 1),
        ["DAY"]         = (Day, 1, 1),
        ["HOUR"]        = (Hour, 1, 1),
        ["MINUTE"]      = (Minute, 1, 1),
        ["SECOND"]      = (Second, 1, 1),
        ["WEEKDAY"]     = (Weekday, 1, 2),
        ["EDATE"]       = (Edate, 2, 2),
        ["DATEDIF"]     = (Datedif, 3, 3),

        // ── Phase 4.2: Math ──────────────────────────────────────────────────
        ["MOD"]         = (Mod, 2, 2),
        ["POWER"]       = (Power, 2, 2),
        ["SQRT"]        = (Sqrt, 1, 1),
        ["INT"]         = (IntFunc, 1, 1),
        ["CEILING"]     = (Ceiling, 2, 2),
        ["CEILING.MATH"] = (CeilingMath, 1, 3),
        ["CEILING.PRECISE"] = (CeilingPrecise, 1, 2),
        ["ISO.CEILING"] = (IsoCeiling, 1, 2),
        ["FLOOR"]       = (Floor, 2, 2),
        ["FLOOR.MATH"]  = (FloorMath, 1, 3),
        ["FLOOR.PRECISE"] = (FloorPrecise, 1, 2),
        ["RANDBETWEEN"] = (Randbetween, 2, 2),
        ["SIGN"]        = (Sign, 1, 1),
        ["LOG"]         = (Log, 1, 2),
        ["LOG10"]       = (Log10, 1, 1),
        ["LN"]          = (Ln, 1, 1),
        ["EXP"]         = (Exp, 1, 1),
        ["PI"]          = (Pi, 0, 0),
        ["FACT"]        = (Fact, 1, 1),

        // ── Phase 4.2: Statistical ───────────────────────────────────────────
        ["LARGE"]       = (Large, 2, 2),
        ["SMALL"]       = (Small, 2, 2),
        ["RANK"]        = (Rank, 2, 3),
        ["RANK.EQ"]     = (RankEq, 2, 3),
        ["RANK.AVG"]    = (RankAvg, 2, 3),
        ["STDEV"]       = (Stdev, 1, 255),
        ["STDEV.S"]     = (Stdev, 1, 255),
        ["STDEVA"]      = (StdevA, 1, 255),
        ["STDEVPA"]     = (StdevPA, 1, 255),
        ["MEDIAN"]      = (Median, 1, 255),
        ["DEVSQ"]       = (Devsq, 1, 255),

        // ── Phase 5: Additional commonly-used functions ──────────────────────

        // Multi-criteria aggregation
        ["SUMIFS"]      = (Sumifs, 3, 255),
        ["COUNTIFS"]    = (Countifs, 2, 255),
        ["AVERAGEIFS"]  = (Averageifs2, 3, 255),
        ["MAXIFS"]      = (Maxifs, 3, 255),
        ["MINIFS"]      = (Minifs, 3, 255),
        ["SUMSQ"]       = (SumSq, 1, 255),
        ["SUMX2MY2"]    = (SumX2My2, 2, 2),
        ["SUMX2PY2"]    = (SumX2Py2, 2, 2),
        ["SUMXMY2"]     = (SumXMy2, 2, 2),

        // Modern lookup
        ["XLOOKUP"]     = (Xlookup, 3, 6),

        // Multi-condition logic
        ["IFS"]         = (Ifs, 2, 255),
        ["SWITCH"]      = (Switch, 3, 255),

        // IS functions
        ["ISBLANK"]     = (Isblank, 1, 1),
        ["ISNUMBER"]    = (Isnumber, 1, 1),
        ["ISTEXT"]      = (Istext, 1, 1),
        ["ISERROR"]     = (Iserror, 1, 1),
        ["ISERR"]       = (Iserr, 1, 1),
        ["ISNA"]        = (Isna, 1, 1),
        ["ISNONTEXT"]   = (Isnontext, 1, 1),
        ["ISLOGICAL"]   = (Islogical, 1, 1),

        // Reference helpers
        ["ROW"]         = (Row, 0, 1),
        ["COLUMN"]      = (Column, 0, 1),
        ["ROWS"]        = (Rows, 1, 1),
        ["COLUMNS"]     = (Columns, 1, 1),
        ["AREAS"]       = (Areas, 1, 1),
        ["SHEET"]       = (SheetFunc, 0, 1),
        ["SHEETS"]      = (SheetsFunc, 0, 1),

        // Text
        ["TEXTJOIN"]    = (Textjoin, 3, 255),
        ["TEXTBEFORE"]  = (Textbefore, 2, 6),
        ["TEXTAFTER"]   = (Textafter, 2, 6),
        ["TEXTSPLIT"]   = (Textsplit, 2, 6),
        ["REGEXTEST"]    = (RegexTest, 2, 3),
        ["REGEXEXTRACT"] = (RegexExtract, 2, 4),
        ["REGEXREPLACE"] = (RegexReplace, 3, 5),

        // Count
        ["COUNTBLANK"]  = (Countblank, 1, 1),

        // Misc
        ["CHOOSE"]      = (Choose, 2, 255),
        ["SUMPRODUCT"]  = (Sumproduct, 1, 255),
        ["ROUNDDOWN"]   = (Rounddown, 2, 2),
        ["ROUNDUP"]     = (Roundup, 2, 2),
        ["TRUNC"]       = (Trunc, 1, 2),
        ["EXACT"]       = (Exact, 2, 2),
        ["CODE"]        = (Code, 1, 1),
        ["CHAR"]        = (Char, 1, 1),
        ["ASC"]         = (Asc, 1, 1),
        // JIS is only the Japanese Excel UI name of DBCS: files store DBCS, and English Excel gives
        // #NAME? for a typed JIS, so it is not a function here either.
        ["DBCS"]        = (Dbcs, 1, 1),
        ["PHONETIC"]    = (Phonetic, 1, 1),
        ["VALUETOTEXT"] = (ValueToText, 1, 2),
        ["ARRAYTOTEXT"] = (ArrayToText, 1, 2),
        ["BAHTTEXT"]    = (BahtText, 1, 1),
        ["ENCODEURL"]   = (EncodeUrl, 1, 1),
        ["FILTERXML"]   = (FilterXml, 2, 2),

        // ── Phase 4a: Math / Trig ────────────────────────────────────────────
        ["SIN"]      = (Sin, 1, 1),
        ["SINH"]     = (Sinh, 1, 1),
        ["COS"]      = (Cos, 1, 1),
        ["COSH"]     = (Cosh, 1, 1),
        ["TAN"]      = (Tan, 1, 1),
        ["TANH"]     = (Tanh, 1, 1),
        ["ASIN"]     = (Asin, 1, 1),
        ["ASINH"]    = (Asinh, 1, 1),
        ["ACOS"]     = (Acos, 1, 1),
        ["ACOSH"]    = (Acosh, 1, 1),
        ["ATAN"]     = (Atan, 1, 1),
        ["ATAN2"]    = (Atan2Func, 2, 2),
        ["ATANH"]    = (Atanh, 1, 1),
        ["ACOT"]     = (Acot, 1, 1),
        ["ACOTH"]    = (Acoth, 1, 1),
        ["COT"]      = (Cot, 1, 1),
        ["COTH"]     = (Coth, 1, 1),
        ["CSC"]      = (Csc, 1, 1),
        ["CSCH"]     = (Csch, 1, 1),
        ["DEGREES"]  = (Degrees, 1, 1),
        ["RADIANS"]  = (Radians, 1, 1),
        ["SEC"]      = (Sec, 1, 1),
        ["SECH"]     = (Sech, 1, 1),
        ["PRODUCT"]  = (Product, 1, 255),
        ["QUOTIENT"] = (Quotient, 2, 2),
        ["GCD"]      = (Gcd, 1, 255),
        ["LCM"]      = (Lcm, 1, 255),
        ["MROUND"]   = (Mround, 2, 2),
        ["COMBIN"]   = (Combin, 2, 2),
        ["COMBINA"]  = (Combina, 2, 2),
        ["PERMUT"]   = (Permut, 2, 2),
        ["PERMUTATIONA"] = (PermutationA, 2, 2),
        ["FACTDOUBLE"] = (FactDouble, 1, 1),
        ["ODD"]      = (Odd, 1, 1),
        ["EVEN"]     = (Even, 1, 1),

        // ── Phase 4a: Date / Time ────────────────────────────────────────────
        ["TIME"]         = (TimeFunc, 3, 3),
        ["TIMEVALUE"]    = (Timevalue, 1, 1),
        ["DATEVALUE"]    = (Datevalue, 1, 1),
        ["EOMONTH"]      = (Eomonth, 2, 2),
        ["WEEKNUM"]      = (Weeknum, 1, 2),
        ["ISOWEEKNUM"]   = (Isoweeknum, 1, 1),
        ["WORKDAY"]      = (Workday, 2, 3),
        ["NETWORKDAYS"]  = (Networkdays, 2, 3),
        ["DAYS"]         = (Days, 2, 2),
        ["DAYS360"]      = (Days360, 2, 3),
        ["YEARFRAC"]     = (Yearfrac, 2, 3),

        // ── Phase 4a: Statistical ────────────────────────────────────────────
        ["FISHER"]           = (Fisher, 1, 1),
        ["FISHERINV"]        = (FisherInv, 1, 1),
        ["PROB"]             = (Prob, 3, 4),
        ["VAR"]              = (VarS, 1, 255),
        ["VAR.S"]            = (VarS, 1, 255),
        ["VARA"]             = (VarA, 1, 255),
        ["VARP"]             = (VarP, 1, 255),
        ["VAR.P"]            = (VarP, 1, 255),
        ["VARPA"]            = (VarPA, 1, 255),
        ["STDEVP"]           = (StdevP, 1, 255),
        ["STDEV.P"]          = (StdevP, 1, 255),
        ["PERCENTILE"]       = (PercentileInc, 2, 2),
        ["PERCENTILE.INC"]   = (PercentileInc, 2, 2),
        ["PERCENTILE.EXC"]   = (PercentileExc, 2, 2),
        ["QUARTILE"]         = (QuartileInc, 2, 2),
        ["QUARTILE.INC"]     = (QuartileInc, 2, 2),
        ["QUARTILE.EXC"]     = (QuartileExc, 2, 2),
        ["TRIMMEAN"]         = (Trimmean, 2, 2),
        ["GEOMEAN"]          = (Geomean, 1, 255),
        ["HARMEAN"]          = (Harmean, 1, 255),
        ["AVEDEV"]           = (Avedev, 1, 255),
        ["PERCENTRANK"]      = (PercentrankInc, 2, 3),
        ["PERCENTRANK.INC"]  = (PercentrankInc, 2, 3),
        ["PERCENTRANK.EXC"]  = (PercentrankExc, 2, 3),
        ["PERCENTOF"]        = (PercentOf, 2, 2),
        ["MODE"]             = (ModeSngl, 1, 255),
        ["MODE.SNGL"]        = (ModeSngl, 1, 255),
        ["MODE.MULT"]        = (ModeMult, 1, 255),
        ["CORREL"]           = (Correl, 2, 2),
        ["COVAR"]            = (CovarianceP, 2, 2),
        ["COVARIANCE.P"]     = (CovarianceP, 2, 2),
        ["COVARIANCE.S"]     = (CovarianceS, 2, 2),
        ["FORECAST"]         = (Forecast, 3, 3),
        ["FORECAST.LINEAR"]  = (Forecast, 3, 3),
        ["INTERCEPT"]        = (Intercept, 2, 2),
        ["PEARSON"]          = (Pearson, 2, 2),
        ["RSQ"]              = (Rsq, 2, 2),
        ["SLOPE"]            = (Slope, 2, 2),
        ["LINEST"]           = (Linest, 1, 4),
        ["LOGEST"]           = (Logest, 1, 4),
        ["TREND"]            = (Trend, 1, 4),
        ["GROWTH"]           = (Growth, 1, 4),
        ["STEYX"]            = (Steyx, 2, 2),

        // ── Phase 4a: Financial ──────────────────────────────────────────────
        ["PMT"]  = (Pmt, 3, 5),
        ["PV"]   = (Pv, 3, 5),
        ["FV"]   = (Fv, 3, 5),
        ["NPER"] = (Nper, 3, 5),
        ["RATE"] = (Rate, 3, 6),
        ["NPV"]  = (Npv, 2, 255),
        ["IRR"]  = (Irr, 1, 2),
        ["SLN"]  = (Sln, 3, 3),

        // ── Phase 4a: Logical / Text ─────────────────────────────────────────
        ["XOR"]         = (Xor, 1, 255),
        ["TRUE"]        = (TrueFunc, 0, 0),
        ["FALSE"]       = (FalseFunc, 0, 0),
        ["ISEVEN"]      = (Iseven, 1, 1),
        ["ISODD"]       = (Isodd, 1, 1),
        ["REPLACE"]     = (Replace, 4, 4),
        ["REPLACEB"]    = (ReplaceB, 4, 4),
        ["CONCATENATE"] = (Concatenate, 1, 255),
        ["T"]           = (TFunc, 1, 1),
        ["HYPERLINK"]   = (Hyperlink, 1, 2),
        ["FIXED"]       = (Fixed, 1, 3),
        ["CLEAN"]       = (Clean, 1, 1),
        ["DOLLAR"]      = (Dollar, 1, 2),

        // ── Phase 4a: Reference ──────────────────────────────────────────────
        ["INDIRECT"] = (Indirect, 1, 2),
        ["ADDRESS"]  = (Address, 2, 5),
        ["LOOKUP"]   = (Lookup, 2, 3),
        ["N"]        = (NFunc, 1, 1),

        // ── Phase 4b: Dynamic arrays ─────────────────────────────────────────
        ["SEQUENCE"] = (Sequence, 1, 4),
        ["RANDARRAY"] = (RandArray, 0, 5),
        ["FILTER"]   = (Filter, 2, 3),
        ["SORT"]     = (Sort, 1, 4),
        ["SORTBY"]   = (SortBy, 2, 255),
        ["TAKE"]     = (Take, 2, 3),
        ["DROP"]     = (Drop, 2, 3),
        ["CHOOSEROWS"] = (ChooseRows, 2, 255),
        ["CHOOSECOLS"] = (ChooseCols, 2, 255),
        ["VSTACK"]   = (VStack, 1, 255),
        ["HSTACK"]   = (HStack, 1, 255),
        ["TOROW"]    = (ToRow, 1, 3),
        ["TOCOL"]    = (ToCol, 1, 3),
        ["WRAPROWS"] = (WrapRows, 2, 3),
        ["WRAPCOLS"] = (WrapCols, 2, 3),
        ["EXPAND"]   = (Expand, 2, 4),
        ["UNIQUE"]   = (Unique, 1, 3),
        ["TRIMRANGE"] = (TrimRange, 1, 3),

        // ── Subtotal ─────────────────────────────────────────────────────────
        ["SUBTOTAL"] = (Subtotal, 2, 255),

        // ── Phase A1: Text ───────────────────────────────────────────────────
        ["UNICHAR"]     = (Unichar, 1, 1),
        ["UNICODE"]     = (UnicodeFunc, 1, 1),
        ["NUMBERVALUE"] = (Numbervalue, 1, 3),

        // ── Phase A1: Math ───────────────────────────────────────────────────
        ["SQRTPI"]      = (Sqrtpi, 1, 1),
        ["MULTINOMIAL"] = (Multinomial, 1, 255),
        ["SERIESSUM"]   = (SeriesSum, 4, 4),

        // ── Phase A1: Matrix ─────────────────────────────────────────────────
        ["MMULT"]    = (Mmult, 2, 2),
        ["MINVERSE"] = (Minverse, 1, 1),
        ["MDETERM"]  = (Mdeterm, 1, 1),
        ["MUNIT"]    = (Munit, 1, 1),

        // ── Phase A1: Date (weekend mask) ───────────────────────────────────
        ["NETWORKDAYS.INTL"] = (NetworkdaysIntl, 2, 4),
        ["WORKDAY.INTL"]     = (WorkdayIntl, 2, 4),

        // ── Phase A1: Lookup ────────────────────────────────────────────────
        ["TRANSPOSE"] = (Transpose, 1, 1),

        // ── Phase A1: Information ────────────────────────────────────────────
        ["TYPE"]       = (TypeFunc, 1, 1),
        ["ERROR.TYPE"] = (ErrorTypeFunc, 1, 1),

        // ── Phase A2: AST-aware reference / information functions ───────────
        // (Implementations live in FormulaEvaluator.EvaluateAstAware; the
        // entries below exist so BuiltInFunctions.Exists/ValidateArgCount
        // recognize them. The Func slot returns #VALUE! as a defensive
        // fallback — the evaluator routes these names to the AST-aware
        // path before this delegate is ever invoked.)
        ["ISREF"]       = (AstAwareStub, 1, 1),
        ["ISFORMULA"]   = (AstAwareStub, 1, 1),
        ["FORMULATEXT"] = (AstAwareStub, 1, 1),
        ["OFFSET"]      = (AstAwareStub, 3, 5),

        // ── Phase A2: Context-aware information ─────────────────────────────
        ["CELL"]        = (CellInfo, 1, 2),
        ["INFO"]        = (InfoFunc, 1, 1),

        // ── Phase A2: AGGREGATE ─────────────────────────────────────────────
        ["AGGREGATE"]   = (Aggregate, 3, 255),
        ["GETPIVOTDATA"] = (GetPivotData, 2, 255),

        // ── Phase A2: CONVERT ───────────────────────────────────────────────
        ["BASE"]        = (BaseFunc, 2, 3),
        ["CONVERT"]     = (Convert, 3, 3),
        ["COMPLEX"]     = (ComplexFunc, 2, 3),
        ["DECIMAL"]     = (DecimalFunc, 2, 2),
        ["DELTA"]       = (Delta, 1, 2),
        ["ERF"]         = (ErfFunc, 1, 2),
        ["ERF.PRECISE"] = (ErfFunc, 1, 1),
        ["ERFC"]        = (ErfcFunc, 1, 1),
        ["ERFC.PRECISE"] = (ErfcFunc, 1, 1),
        ["GESTEP"]      = (Gestep, 1, 2),
        ["IMABS"]       = (ImAbs, 1, 1),
        ["IMARGUMENT"]  = (ImArgument, 1, 1),
        ["IMAGINARY"]   = (Imaginary, 1, 1),
        ["IMCONJUGATE"] = (ImConjugate, 1, 1),
        ["IMCOS"]       = (ImCos, 1, 1),
        ["IMCOSH"]      = (ImCosh, 1, 1),
        ["IMCOT"]       = (ImCot, 1, 1),
        ["IMCSC"]       = (ImCsc, 1, 1),
        ["IMCSCH"]      = (ImCsch, 1, 1),
        ["IMDIV"]       = (ImDiv, 2, 2),
        ["IMEXP"]       = (ImExp, 1, 1),
        ["IMLN"]        = (ImLn, 1, 1),
        ["IMLOG10"]     = (ImLog10, 1, 1),
        ["IMLOG2"]      = (ImLog2, 1, 1),
        ["IMPOWER"]     = (ImPower, 2, 2),
        ["IMPRODUCT"]   = (ImProduct, 1, 255),
        ["IMREAL"]      = (ImReal, 1, 1),
        ["IMSIN"]       = (ImSin, 1, 1),
        ["IMSINH"]      = (ImSinh, 1, 1),
        ["IMSQRT"]      = (ImSqrt, 1, 1),
        ["IMSUB"]       = (ImSub, 2, 2),
        ["IMSUM"]       = (ImSum, 1, 255),
        ["IMSEC"]       = (ImSec, 1, 1),
        ["IMSECH"]      = (ImSech, 1, 1),
        ["IMTAN"]       = (ImTan, 1, 1),
        ["BIN2DEC"]     = (Bin2Dec, 1, 1),
        ["BIN2HEX"]     = (Bin2Hex, 1, 2),
        ["BIN2OCT"]     = (Bin2Oct, 1, 2),
        ["DEC2BIN"]     = (Dec2Bin, 1, 2),
        ["DEC2HEX"]     = (Dec2Hex, 1, 2),
        ["DEC2OCT"]     = (Dec2Oct, 1, 2),
        ["HEX2BIN"]     = (Hex2Bin, 1, 2),
        ["HEX2DEC"]     = (Hex2Dec, 1, 1),
        ["HEX2OCT"]     = (Hex2Oct, 1, 2),
        ["OCT2BIN"]     = (Oct2Bin, 1, 2),
        ["OCT2DEC"]     = (Oct2Dec, 1, 1),
        ["OCT2HEX"]     = (Oct2Hex, 1, 2),
        ["BITAND"]      = (BitAnd, 2, 2),
        ["BITOR"]       = (BitOr, 2, 2),
        ["BITXOR"]      = (BitXor, 2, 2),
        ["BITLSHIFT"]   = (BitLShift, 2, 2),
        ["BITRSHIFT"]   = (BitRShift, 2, 2),

        // ── Phase A1: Database functions ─────────────────────────────────────
        ["DSUM"]     = (DSum, 3, 3),
        ["DAVERAGE"] = (DAverage, 3, 3),
        // field is optional: =DCOUNT(database,criteria)/DCOUNTA(database,criteria) counts ALL
        // matching records, not just numeric/non-blank ones in a specific field (see DCount/DCountA).
        ["DCOUNT"]   = (DCount, 2, 3),
        ["DCOUNTA"]  = (DCountA, 2, 3),
        ["DGET"]     = (DGet, 3, 3),
        ["DMAX"]     = (DMax, 3, 3),
        ["DMIN"]     = (DMin, 3, 3),
        ["DPRODUCT"] = (DProduct, 3, 3),
        ["DSTDEV"]   = (DStdev, 3, 3),
        ["DSTDEVP"]  = (DStdevP, 3, 3),
        ["DVAR"]     = (DVar, 3, 3),
        ["DVARP"]    = (DVarP, 3, 3),

        // ── Phase B1: Normal distribution ───────────────────────────────────
        ["NORMDIST"]     = (NormDist, 4, 4),
        ["NORM.DIST"]    = (NormDist, 4, 4),
        ["NORMINV"]      = (NormInv, 3, 3),
        ["NORM.INV"]     = (NormInv, 3, 3),
        ["NORMSDIST"]    = (NormSDistCompat, 1, 1),
        ["NORM.S.DIST"]  = (NormSDist, 2, 2),
        ["NORMSINV"]     = (NormSInvFunc, 1, 1),
        ["NORM.S.INV"]   = (NormSInvFunc, 1, 1),
        ["PHI"]          = (Phi, 1, 1),
        ["GAUSS"]        = (Gauss, 1, 1),
        ["STANDARDIZE"]  = (Standardize, 3, 3),

        // ── Phase B2: T, F, Chi-Squared + Tests ─────────────────────────────
        ["TDIST"]        = (TDistCompat, 3, 3),
        ["T.DIST"]       = (TDist, 3, 3),
        ["T.DIST.RT"]    = (TDistRt, 2, 2),
        ["T.DIST.2T"]    = (TDist2T, 2, 2),
        ["TINV"]         = (TInv2TFunc, 2, 2),
        ["T.INV"]        = (TInvFunc, 2, 2),
        ["T.INV.2T"]     = (TInv2TFunc, 2, 2),
        ["TTEST"]        = (TTest, 4, 4),
        ["T.TEST"]       = (TTest, 4, 4),
        ["ZTEST"]        = (ZTest, 2, 3),
        ["Z.TEST"]       = (ZTest, 2, 3),
        ["FDIST"]        = (FDistRt, 3, 3),
        ["F.DIST"]       = (FDist, 4, 4),
        ["F.DIST.RT"]    = (FDistRt, 3, 3),
        ["FINV"]         = (FInvRt, 3, 3),
        ["F.INV"]        = (FInvFunc, 3, 3),
        ["F.INV.RT"]     = (FInvRt, 3, 3),
        ["FTEST"]        = (FTest, 2, 2),
        ["F.TEST"]       = (FTest, 2, 2),
        ["CHIDIST"]      = (ChiSqDistRt, 2, 2),
        ["CHISQ.DIST"]   = (ChiSqDist, 3, 3),
        ["CHISQ.DIST.RT"]= (ChiSqDistRt, 2, 2),
        ["CHIINV"]       = (ChiSqInvRt, 2, 2),
        ["CHISQ.INV"]    = (ChiSqInvFunc, 2, 2),
        ["CHISQ.INV.RT"] = (ChiSqInvRt, 2, 2),
        ["CHITEST"]      = (ChiSqTest, 2, 2),
        ["CHISQ.TEST"]   = (ChiSqTest, 2, 2),

        // ── Phase B3: Descriptive statistics ────────────────────────────────
        ["SKEW"]             = (Skew, 1, 255),
        ["SKEW.P"]           = (SkewP, 1, 255),
        ["KURT"]             = (Kurt, 1, 255),
        ["FREQUENCY"]        = (Frequency, 2, 2),
        ["CONFIDENCE"]       = (ConfidenceNorm, 3, 3),
        ["CONFIDENCE.NORM"]  = (ConfidenceNorm, 3, 3),
        ["CONFIDENCE.T"]     = (ConfidenceT, 3, 3),

        // ── Phase B4: Discrete distributions ────────────────────────────────
        ["BINOMDIST"]        = (BinomDist, 4, 4),
        ["BINOM.DIST"]       = (BinomDist, 4, 4),
        ["BINOM.DIST.RANGE"] = (BinomDistRange, 3, 4),
        ["CRITBINOM"]        = (BinomInv, 3, 3),
        ["BINOM.INV"]        = (BinomInv, 3, 3),
        ["NEGBINOMDIST"]     = (NegbinomDistCompat, 3, 3),
        ["NEGBINOM.DIST"]    = (NegbinomDist, 4, 4),
        ["POISSON"]          = (PoissonDist, 3, 3),
        ["POISSON.DIST"]     = (PoissonDist, 3, 3),
        ["HYPGEOMDIST"]      = (HypergeomDistCompat, 4, 4),
        ["HYPGEOM.DIST"]     = (HypergeomDist, 5, 5),

        // ── Phase B5: Continuous distributions ──────────────────────────────
        ["EXPONDIST"]        = (ExponDist, 3, 3),
        ["EXPON.DIST"]       = (ExponDist, 3, 3),
        ["WEIBULL"]          = (WeibullDist, 4, 4),
        ["WEIBULL.DIST"]     = (WeibullDist, 4, 4),
        ["GAMMADIST"]        = (GammaDist, 4, 4),
        ["GAMMA.DIST"]       = (GammaDist, 4, 4),
        ["GAMMAINV"]         = (GammaInvFunc, 3, 3),
        ["GAMMA.INV"]        = (GammaInvFunc, 3, 3),
        ["GAMMALN"]          = (GammaLnFunc, 1, 1),
        ["GAMMALN.PRECISE"]  = (GammaLnFunc, 1, 1),
        ["GAMMA"]            = (GammaFunc, 1, 1),
        ["BETA.DIST"]        = (BetaDist, 4, 6),
        ["BETADIST"]         = (BetaDistCompat, 3, 5),
        ["BETA.INV"]         = (BetaInvFunc, 3, 5),
        ["BETAINV"]          = (BetaInvFunc, 3, 5),
        ["LOGNORM.DIST"]     = (LognormDist, 4, 4),
        ["LOGNORMDIST"]      = (LognormDistCompat, 3, 3),
        ["LOGNORM.INV"]      = (LognormInv, 3, 3),
        ["LOGINV"]           = (LognormInv, 3, 3),

        // ── Phase C: Financial functions ─────────────────────────────────────
        ["ISPMT"]     = (Ispmt, 4, 4),
        ["IPMT"]      = (Ipmt, 4, 6),
        ["PPMT"]      = (Ppmt, 4, 6),
        ["CUMIPMT"]   = (Cumipmt, 6, 6),
        ["CUMPRINC"]  = (Cumprinc, 6, 6),
        ["EFFECT"]    = (Effect, 2, 2),
        ["NOMINAL"]   = (Nominal, 2, 2),
        ["MIRR"]      = (Mirr, 3, 3),
        ["XIRR"]      = (Xirr, 2, 3),
        ["XNPV"]      = (Xnpv, 3, 3),
        ["RRI"]       = (Rri, 3, 3),
        ["PDURATION"] = (Pduration, 3, 3),
        ["FVSCHEDULE"]= (Fvschedule, 2, 2),
        // Depreciation
        ["DB"]        = (Db, 4, 5),
        ["DDB"]       = (Ddb, 4, 5),
        ["VDB"]       = (Vdb, 5, 7),
        ["SYD"]       = (Syd, 4, 4),
        ["AMORDEGRC"] = (Amordegrc, 6, 7),
        ["AMORLINC"]  = (Amorlinc, 6, 7),
        // Dollar conversion
        ["DOLLARDE"]  = (Dollarde, 2, 2),
        ["DOLLARFR"]  = (Dollarfr, 2, 2),
        // Bond/discount
        ["DISC"]      = (Disc, 4, 5),
        ["INTRATE"]   = (Intrate, 4, 5),
        ["RECEIVED"]  = (Received, 4, 5),
        ["ACCRINT"]   = (Accrint, 6, 8),
        ["ACCRINTM"]  = (Accrintm, 3, 5),
        ["TBILLEQ"]   = (Tbilleq, 3, 3),
        ["TBILLPRICE"]= (Tbillprice, 3, 3),
        ["TBILLYIELD"]= (Tbillyield, 3, 3),
        // Coupon
        ["COUPDAYBS"] = (Coupdaybs, 3, 4),
        ["COUPDAYS"]  = (Coupdays, 3, 4),
        ["COUPDAYSNC"]= (Coupdaysnc, 3, 4),
        ["COUPNCD"]   = (Coupncd, 3, 4),
        ["COUPNUM"]   = (Coupnum, 3, 4),
        ["COUPPCD"]   = (Couppcd, 3, 4),
        // Price/Yield
        ["PRICE"]     = (Price, 6, 7),
        ["YIELD"]     = (Yield, 6, 7),
        ["PRICEDISC"] = (Pricedisc, 4, 5),
        ["PRICEMAT"]  = (Pricemat, 5, 6),
        ["YIELDDISC"] = (Yielddisc, 4, 5),
        ["YIELDMAT"]  = (Yieldmat, 5, 6),
        ["DURATION"]  = (Duration, 5, 6),
        ["MDURATION"] = (Mduration, 5, 6),
        // Odd coupon
        ["ODDFPRICE"] = (Oddfprice, 8, 9),
        ["ODDFYIELD"] = (Oddfyield, 8, 9),
        ["ODDLPRICE"] = (Oddlprice, 7, 8),
        ["ODDLYIELD"] = (Oddlyield, 7, 8),

        // ── Phase D: Lambda / higher-order functions ─────────────────────────
        // LET and LAMBDA are AST-aware special forms handled by FormulaEvaluator;
        // they are not registered here but are recognised by name before the built-in
        // lookup so they don't return #NAME?.  The higher-order helpers below ARE
        // registered because they receive their lambda arg as a pre-evaluated LambdaValue.
        ["MAP"]       = (MapFunc,       2, 255),
        ["REDUCE"]    = (ReduceFunc,    2, 3),
        ["SCAN"]      = (ScanFunc,      2, 3),
        ["BYROW"]     = (ByRowFunc,     2, 2),
        ["BYCOL"]     = (ByColFunc,     2, 2),
        ["MAKEARRAY"] = (MakeArrayFunc, 3, 3),
        ["ISOMITTED"] = (IsOmitted,     1, 1),

        // Grouping / pivoting (dispatched by FormulaEvaluator.EvaluateGroupByFamily).
        ["GROUPBY"]   = (GroupByRegistryStub, 3, 8),
        ["PIVOTBY"]   = (GroupByRegistryStub, 4, 11),

        // Exponential triple smoothing forecasts.
        ["FORECAST.ETS"]             = (ForecastEts, 3, 6),
        ["FORECAST.ETS.CONFINT"]     = (ForecastEtsConfint, 3, 7),
        ["FORECAST.ETS.SEASONALITY"] = (ForecastEtsSeasonality, 2, 4),
        ["FORECAST.ETS.STAT"]        = (ForecastEtsStat, 3, 6),
    };

    private static readonly HashSet<string> VolatileFunctions = ["NOW", "TODAY", "RAND", "RANDBETWEEN", "RANDARRAY", "INDIRECT", "OFFSET", "CELL", "INFO"];
    private static readonly string[] SpecialFunctionNames = ["LET", "LAMBDA", "SINGLE"];

    // Lazily computed (rather than an eager field initializer) so that any functions
    // registered by a static constructor on another partial declaration of this class
    // (e.g. BESSELI/J/K/Y in BuiltInFunctions.Engineering.cs) are guaranteed to already
    // be present in `Functions` by the time this is first read. All static field
    // initializers across every partial file run before any explicit static
    // constructor body executes, so an eager initializer here would snapshot
    // `Functions.Keys` too early and miss those registrations; a lazy read happens
    // only after the type is fully initialized.
    private static IReadOnlyCollection<string>? _functionNames;

    /// <summary>Recognized built-in and special-form function names.</summary>
    public static IReadOnlyCollection<string> Names =>
        _functionNames ??= Array.AsReadOnly(Functions.Keys.Concat(SpecialFunctionNames).ToArray());

    /// <summary>True if the function recalculates on every pass regardless of input changes.</summary>
    public static bool IsVolatile(string name) => VolatileFunctions.Contains(name);

    /// <summary>
    /// Argument-aware refinement of <see cref="IsVolatile(string)"/>: CELL and INFO are only
    /// SOMETIMES volatile in Excel. CELL("width", ...) reports static layout metadata (not live
    /// state), and INFO(...) is non-volatile for a fixed set of constant info-types (directory/
    /// origin/osversion/recalc/release/system). Every other volatile name -- and CELL/INFO
    /// calls whose first argument isn't a compile-time constant string -- stay unconditionally
    /// volatile, matching <see cref="IsVolatile(string)"/>.
    /// </summary>
    public static bool IsVolatile(FunctionCallNode func)
    {
        if (!VolatileFunctions.Contains(func.FunctionName))
            return false;

        if (func.FunctionName is not ("CELL" or "INFO") ||
            func.Arguments.Count == 0 ||
            func.Arguments[0] is not StringNode { Value: var infoTypeArg })
        {
            return true;
        }

        var infoType = infoTypeArg.Trim();
        return func.FunctionName switch
        {
            "CELL" => !string.Equals(infoType, "width", StringComparison.OrdinalIgnoreCase),
            "INFO" => !NonVolatileInfoTypes.Contains(infoType.ToLowerInvariant()),
            _ => true,
        };
    }

    private static readonly HashSet<string> NonVolatileInfoTypes =
        ["directory", "origin", "osversion", "recalc", "release", "system"];

    /// <summary>Check if a function name is registered.</summary>
    public static bool Exists(string name) => Functions.ContainsKey(name);

    /// <summary>Get a function by name.</summary>
    public static (FormulaFunction Func, int MinArgs, int MaxArgs) Get(string name) => WithShapePolicy(name, Functions[name]);

    /// <summary>Try to get a function by name.</summary>
    public static bool TryGet(string name, out (FormulaFunction Func, int MinArgs, int MaxArgs) entry)
    {
        if (!Functions.TryGetValue(name, out entry)) return false;
        entry = WithShapePolicy(name, entry);
        return true;
    }

    // Excel pads array arguments whose lengths disagree on an axis with #N/A (measured: LEFT, MID, REPT, TEXT,
    // ROUND, PMT, FIND, DATEDIF, ... all do), which the shared broadcast helpers now implement. A few
    // Analysis-ToolPak style functions behave differently in Excel (CONVERT answers a plain #VALUE!, the
    // DEC2BIN family a #VALUE! array, EDATE/EOMONTH reject the array outright); until each is measured they keep
    // the conservative whole-result #VALUE! for conflicting shapes.
    private static readonly HashSet<string> ConflictingShapesAreValueError = new(StringComparer.OrdinalIgnoreCase)
    {
        "CONVERT", "COMPLEX", "EDATE", "EOMONTH", "HYPERLINK", "FILTERXML",
        "DEC2BIN", "DEC2HEX", "DEC2OCT", "BIN2HEX", "BIN2OCT", "HEX2BIN", "HEX2OCT", "OCT2BIN", "OCT2HEX",
        "BITAND", "BITOR", "BITXOR", "BITLSHIFT", "BITRSHIFT",
    };

    private static readonly Dictionary<string, FormulaFunction> ShapeCheckedFunctions = new(StringComparer.OrdinalIgnoreCase);

    private static (FormulaFunction Func, int MinArgs, int MaxArgs) WithShapePolicy(string name, (FormulaFunction Func, int MinArgs, int MaxArgs) entry)
    {
        if (!ConflictingShapesAreValueError.Contains(name)) return entry;
        FormulaFunction wrapped;
        lock (ShapeCheckedFunctions)
        {
            if (!ShapeCheckedFunctions.TryGetValue(name, out wrapped!))
            {
                var inner = entry.Func;
                wrapped = (args, ctx) => HasConflictingArrayShapes(args) ? ErrorValue.Value : inner(args, ctx);
                ShapeCheckedFunctions[name] = wrapped;
            }
        }

        return (wrapped, entry.MinArgs, entry.MaxArgs);
    }

    /// <summary>True when two array arguments disagree on an axis and neither is length 1 there.</summary>
    private static bool HasConflictingArrayShapes(IReadOnlyList<ScalarValue> args)
    {
        int rows = 1, cols = 1;
        foreach (var arg in args)
        {
            if (arg is not RangeValue range) continue;
            if (range.RowCount != 1)
            {
                if (rows != 1 && rows != range.RowCount) return true;
                rows = range.RowCount;
            }

            if (range.ColCount != 1)
            {
                if (cols != 1 && cols != range.ColCount) return true;
                cols = range.ColCount;
            }
        }

        return false;
    }

    /// <summary>Validate argument count for a function.</summary>
    public static bool ValidateArgCount(string name, int count)
    {
        if (!Functions.TryGetValue(name, out var entry)) return false;
        return count >= entry.MinArgs && count <= entry.MaxArgs;
    }

    // ── R22-statistical-functions-deep-2 ─────────────────────────────────────────
    // MODE.MULT (array of every most-frequent value, in first-appearance order) was
    // entirely unregistered, so calling it evaluated to #NAME? instead of a computed
    // result.
    // TREND / GROWTH / LINEST / LOGEST live in BuiltInFunctions.StatisticalCore.MultiRegression.cs
    // (verified cell-by-cell against Excel through COM).

    private static ScalarValue ModeMult(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        var (nums, err) = CollectModeNumbers(args);
        if (err is not null) return err;

        var freq = new Dictionary<double, int>();
        var order = new List<double>();
        foreach (var value in nums!)
        {
            if (!freq.ContainsKey(value)) order.Add(value);
            freq[value] = freq.GetValueOrDefault(value) + 1;
        }

        if (freq.Count == 0) return ErrorValue.NA;
        var maxFreq = freq.Values.Max();
        if (maxFreq < 2) return ErrorValue.NA;

        var modes = order.Where(key => freq[key] == maxFreq).ToList();
        var result = new ScalarValue[modes.Count, 1];
        for (var i = 0; i < modes.Count; i++) result[i, 0] = new NumberValue(modes[i]);
        return new RangeValue(result);
    }

}

/// <summary>
/// Context interface provided to built-in functions during evaluation.
/// </summary>
public interface IEvalContext
{
    ScalarValue GetCellValue(uint row, uint col);
    ScalarValue GetCellValue(string sheetName, uint row, uint col);
    IReadOnlyList<ScalarValue> GetRangeValues(uint startRow, uint startCol, uint endRow, uint endCol);
    IReadOnlyList<ScalarValue> GetRangeValues(string sheetName, uint startRow, uint startCol, uint endRow, uint endCol);

    /// <summary>
    /// Try to resolve a named range to a GridRange.
    /// Returns null if the name is not defined.
    /// </summary>
    Model.GridRange? TryResolveNamedRange(string name);

    /// <summary>
    /// Returns the sheet name for the given SheetId, or null if not found.
    /// Used by the evaluator to expand cross-sheet named ranges.
    /// </summary>
    string? TryGetSheetName(Model.SheetId sheetId);

    /// <summary>Returns true when the named sheet can be resolved in the current workbook context.</summary>
    bool SheetExists(string sheetName);

    /// <summary>Returns true if the row is hidden (filter, manual, or group collapse).</summary>
    bool IsRowHidden(uint row);

    /// <summary>Returns true if the row is hidden (filter, manual, or group collapse) on a named sheet.</summary>
    bool IsRowHidden(string sheetName, uint row);

    /// <summary>Returns true if the row is hidden by an active filter.</summary>
    bool IsRowFilterHidden(uint row);

    /// <summary>Returns true if the row is hidden by an active filter on a named sheet.</summary>
    bool IsRowFilterHidden(string sheetName, uint row);

    /// <summary>Returns the current evaluation sheet (the formula's host sheet), or null when no sheet context.</summary>
    Model.Sheet? CurrentSheet { get; }

    /// <summary>Scope used for unqualified defined names, independent of the formula host sheet.</summary>
    Model.SheetId? NameLookupSheetId => CurrentSheet?.Id;

    /// <summary>Optional per-call application context for view-dependent formula results.</summary>
    FormulaEvaluationOptions? EvaluationOptions => null;

    /// <summary>Returns the current workbook, or null when no workbook context.</summary>
    Model.Workbook? CurrentWorkbook { get; }

    /// <summary>True when formula date serials should use the workbook's 1904 date system.</summary>
    bool Uses1904DateSystem => CurrentWorkbook?.Uses1904DateSystem == true;

    /// <summary>Returns the formula cell address, or null when evaluating without a host cell.</summary>
    Model.CellAddress? CurrentCellAddress => null;

    /// <summary>
    /// True while <see cref="FreeX.Core.Calc"/>'s RecalcEngine.RunIterativeCalc is actively
    /// re-evaluating a circular-reference group as part of Iterative Calculation's bounded
    /// fixed-point loop (<see cref="Model.Workbook.IterativeCalculation"/> on). INDIRECT's
    /// self-reference re-entrancy guard (see BuiltInFunctions.Lookup.Indirect.cs's
    /// IsIndirectSelfReference) is suppressed while this is true: reading the currently-evaluating
    /// cell's own address returns its current (previous-iteration) stored value instead of the
    /// RuntimeCircularSelfReference sentinel, matching Excel's own fixed-point read pattern for
    /// iterative calculation (the same shape of read a direct A1=A1+1 self-loop already gets via
    /// this same iteration loop). Default: false everywhere else, preserving the sentinel's
    /// existing non-iterative behaviour.
    /// </summary>
    bool IsIterativeCalculationPass => false;

    /// <summary>Try to get the underlying cell on the current sheet (for FORMULATEXT/ISFORMULA).</summary>
    Model.Cell? TryGetCell(uint row, uint col);

    /// <summary>Try to get the underlying cell on a named sheet (for FORMULATEXT/ISFORMULA).</summary>
    Model.Cell? TryGetCell(string sheetName, uint row, uint col);

    /// <summary>
    /// Look up a local variable binding created by LET or a LAMBDA invocation.
    /// Returns null if the name is not bound in the current scope.
    /// Default: no local bindings.
    /// </summary>
    ScalarValue? TryResolveLambdaBinding(string name) => null;

    /// <summary>
    /// Try to retrieve the raw formula-expression text for a defined name that is bound
    /// to a formula rather than a plain cell range (e.g. DateOfFirst = DATE(2011,1,1)).
    /// Returns null if the name is not a named formula in the current workbook.
    /// The returned text does NOT include the leading '='.
    /// Default: no named formulas.
    /// </summary>
    string? TryGetNamedFormulaText(string name) => null;

    /// <summary>
    /// Invoke a LambdaValue with pre-evaluated scalar arguments, creating a new scope.
    /// Default: returns #VALUE! — implementations that support LAMBDA must override this.
    /// </summary>
    ScalarValue InvokeLambda(LambdaValue lambda, IReadOnlyList<ScalarValue> args) => ErrorValue.Value;
}

