namespace FreeX.Core.IO;

/// <summary>
/// The prefixes Excel stores before the names of functions newer than its original file formats:
/// <c>_xlfn.</c>, and <c>_xlfn._xlws.</c> for FILTER and SORT. Without one, Excel reads the call as
/// an unknown name and shows #NAME?. The list is the one Excel 365 writes: each function was
/// entered in Excel and saved to .xlsx, .xlsb and .xls, and the stored name read back.
/// </summary>
internal static class ExcelFunctionPrefixes
{
    public const string Future = "_xlfn.";
    public const string Worksheet = "_xlfn._xlws.";

    private static readonly HashSet<string> FutureFunctions = new(StringComparer.OrdinalIgnoreCase)
    {
        "ACOT", "ACOTH", "AGGREGATE", "ANCHORARRAY", "ARABIC", "ARRAYTOTEXT", "BASE", "BETA.DIST", "BETA.INV",
        "BINOM.DIST", "BINOM.DIST.RANGE", "BINOM.INV", "BITAND", "BITLSHIFT", "BITOR", "BITRSHIFT",
        "BITXOR", "BYCOL", "BYROW", "CEILING.MATH", "CEILING.PRECISE", "CHISQ.DIST", "CHISQ.DIST.RT",
        "CHISQ.INV", "CHISQ.INV.RT", "CHISQ.TEST", "CHOOSECOLS", "CHOOSEROWS", "COMBINA", "CONCAT",
        "CONFIDENCE.NORM", "CONFIDENCE.T", "COT", "COTH", "COVARIANCE.P", "COVARIANCE.S", "CSC", "CSCH",
        "DAYS", "DECIMAL", "DETECTLANGUAGE", "DROP", "ENCODEURL", "ERF.PRECISE", "ERFC.PRECISE", "EXPAND",
        "EXPON.DIST", "F.DIST", "F.DIST.RT", "F.INV", "F.INV.RT", "F.TEST", "FIELDVALUE", "FILTERXML",
        "FLOOR.MATH", "FLOOR.PRECISE", "FORECAST.ETS", "FORECAST.ETS.CONFINT", "FORECAST.ETS.SEASONALITY",
        "FORECAST.ETS.STAT", "FORECAST.LINEAR", "GAMMA", "GAMMA.DIST", "GAMMA.INV", "GAMMALN.PRECISE",
        "GAUSS", "GROUPBY", "HSTACK", "HYPGEOM.DIST", "IFNA", "IFS", "IMAGE", "IMCOSH", "IMCOT", "IMCSC",
        "IMCSCH", "IMSEC", "IMSECH", "IMSINH", "IMTAN", "ISOMITTED", "ISOWEEKNUM", "LAMBDA", "LET",
        "LOGNORM.DIST", "LOGNORM.INV", "MAKEARRAY", "MAP", "MAXIFS", "MINIFS", "MODE.MULT", "MODE.SNGL",
        "MUNIT", "NEGBINOM.DIST", "NORM.DIST", "NORM.INV", "NORM.S.DIST", "NORM.S.INV", "NUMBERVALUE",
        "PDURATION", "PERCENTILE.EXC", "PERCENTILE.INC", "PERCENTOF", "PERCENTRANK.EXC", "PERCENTRANK.INC",
        "PERMUTATIONA", "PHI", "PIVOTBY", "POISSON.DIST", "QUARTILE.EXC", "QUARTILE.INC", "RANDARRAY",
        "REDUCE", "REGEXEXTRACT", "REGEXREPLACE", "REGEXTEST", "RRI", "SCAN", "SEC", "SECH", "SEQUENCE",
        "SHEET", "SHEETS", "SINGLE", "SKEW.P", "SORTBY", "STDEV.P", "STDEV.S", "STOCKHISTORY", "SWITCH",
        "T.DIST", "T.DIST.2T", "T.DIST.RT", "T.INV", "T.INV.2T", "T.TEST", "TAKE", "TEXTAFTER", "TEXTBEFORE",
        "TEXTJOIN", "TEXTSPLIT", "TOCOL", "TOROW", "TRANSLATE", "TRIMRANGE", "UNICHAR", "UNICODE", "UNIQUE",
        "VALUETOTEXT", "VAR.P", "VAR.S", "VSTACK", "WEIBULL.DIST", "WRAPCOLS", "WRAPROWS", "XLOOKUP",
        "XMATCH", "XOR", "Z.TEST",
    };

    private static readonly HashSet<string> WorksheetFunctions = new(StringComparer.OrdinalIgnoreCase)
    {
        "FILTER", "SORT",
    };

    /// <summary>
    /// The prefix Excel stores before <paramref name="name"/> (without a prefix of its own), or an
    /// empty string for a function of the original formats, a user-defined function or a name.
    /// </summary>
    public static string For(string name) =>
        WorksheetFunctions.Contains(name) ? Worksheet
        : FutureFunctions.Contains(name) ? Future
        : string.Empty;

    // Functions of Excel 2007 and 2010 that .xlsx and .xlsb store bare but .xls, which is older,
    // stores as _xlfn. names, as Excel does.
    private static readonly HashSet<string> NewerThanBiff8 = new(StringComparer.OrdinalIgnoreCase)
    {
        "AVERAGEIF", "AVERAGEIFS", "BAHTTEXT", "COUNTIFS", "CUBEKPIMEMBER", "CUBEMEMBER", "CUBEMEMBERPROPERTY",
        "CUBERANKEDMEMBER", "CUBESET", "CUBESETCOUNT", "CUBEVALUE", "ECMA.CEILING", "IFERROR", "ISO.CEILING",
        "NETWORKDAYS.INTL", "RTD", "SUMIFS", "WORKDAY.INTL",
    };

    /// <summary>The prefix for a function an .xls file stores by name: <see cref="For"/>, and the
    /// functions of Excel 2007 and 2010.</summary>
    public static string ForBiff8(string name) =>
        NewerThanBiff8.Contains(name) ? Future : For(name);

    /// <summary>
    /// The prefix for a function an .xlsb file stores by name, which is the one .xls uses: the
    /// Excel 2007 functions outside the function table (ISO.CEILING, NETWORKDAYS.INTL...) are written
    /// bare in .xlsx but with <c>_xlfn.</c> in .xlsb, as Excel does.
    /// </summary>
    public static string ForBinary(string name) => ForBiff8(name);

    /// <summary>
    /// <paramref name="formula"/> with every call to a function Excel stores with a prefix given it,
    /// and nothing else changed: text in quotes, quoted sheet names, sheet and book qualifiers and
    /// names already prefixed are left as they are.
    /// </summary>
    public static string AddToCalls(string formula) => AddToCalls(formula, For);

    /// <summary><see cref="AddToCalls(string)"/> with the prefixes an .xls file stores.</summary>
    public static string AddToBiff8Calls(string formula) => AddToCalls(formula, ForBiff8);

    /// <summary>The names of the functions <paramref name="formula"/> calls that carry a prefix.</summary>
    public static IEnumerable<string> PrefixedCalls(string formula) =>
        System.Text.RegularExpressions.Regex.Matches(formula, @"(?<![\w.\\])(_xlfn\.(?:_xlws\.)?[A-Za-z][\w.]*)\(")
            .Select(match => match.Groups[1].Value)
            .Distinct(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The names of the functions <paramref name="formula"/> calls, outside text, quoted sheet
    /// names and brackets.
    /// </summary>
    public static IEnumerable<string> CalledNames(string formula)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < formula.Length; index++)
        {
            var ch = formula[index];
            if (ch is '"' or '\'')
            {
                // A doubled quote is one inside the text.
                var close = index + 1;
                while (close < formula.Length)
                {
                    if (formula[close] == ch)
                    {
                        if (close + 1 < formula.Length && formula[close + 1] == ch)
                        {
                            close += 2;
                            continue;
                        }

                        break;
                    }

                    close++;
                }

                index = close;
                continue;
            }

            if (ch is '[' or '{')
            {
                var close = formula.IndexOf(ch == '[' ? ']' : '}', index);
                if (close < 0)
                    break;
                index = close;
                continue;
            }

            if (!(char.IsLetter(ch) || ch is '_' or '\\') ||
                (index > 0 && (char.IsLetterOrDigit(formula[index - 1]) || formula[index - 1] is '_' or '.' or '\\' or '!' or '$')))
            {
                continue;
            }

            var end = index + 1;
            while (end < formula.Length && (char.IsLetterOrDigit(formula[end]) || formula[end] is '_' or '.' or '\\'))
                end++;
            if (end < formula.Length && formula[end] == '(')
                names.Add(formula[index..end]);
            index = end - 1;
        }

        return names;
    }

    private static string AddToCalls(string formula, Func<string, string> prefixFor)
    {
        if (string.IsNullOrEmpty(formula))
            return formula;

        var output = new System.Text.StringBuilder(formula.Length + 16);
        var i = 0;
        while (i < formula.Length)
        {
            var ch = formula[i];
            if (ch is '"' or '\'')
            {
                // A string or a quoted sheet name; a doubled quote is part of it.
                var end = i + 1;
                while (end < formula.Length && !(formula[end] == ch && (end + 1 >= formula.Length || formula[end + 1] != ch)))
                    end += formula[end] == ch ? 2 : 1;
                end = Math.Min(end + 1, formula.Length);
                output.Append(formula, i, end - i);
                i = end;
                continue;
            }

            if (!(char.IsLetter(ch) || ch == '_') || (i > 0 && IsNamePart(formula[i - 1])))
            {
                output.Append(ch);
                i++;
                continue;
            }

            var start = i;
            while (i < formula.Length && IsNamePart(formula[i]))
                i++;
            var name = formula[start..i];
            var isCall = i < formula.Length && formula[i] == '(';
            var qualified = start > 0 && formula[start - 1] is '!' or ']';
            if (isCall && !qualified && !name.StartsWith('_'))
                output.Append(prefixFor(name));
            output.Append(name);
        }

        return output.ToString();
    }

    private static bool IsNamePart(char ch) => char.IsLetterOrDigit(ch) || ch is '_' or '.' or '\\';
}
