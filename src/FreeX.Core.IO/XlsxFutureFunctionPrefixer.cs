using System.Text;
using FreeX.Core.Formula;

namespace FreeX.Core.IO;

/// <summary>
/// Adds the OOXML storage prefixes Excel needs for functions newer than the original file format:
/// <c>_xlfn.</c> before a "future function" name and <c>_xleta.</c> before a built-in function passed by
/// name as a LAMBDA argument (GROUPBY(A2:A9,B2:B9,SUM) is stored as
/// <c>_xlfn.GROUPBY(A2:A9,B2:B9,_xleta.SUM)</c>). Without them Excel shows #NAME? for the cell.
/// ClosedXML already prefixes most future functions on a full save; this covers the ones it does not know
/// and the source-package patch path, which writes formula text directly. Existing prefixes are kept, so
/// running it twice changes nothing.
/// </summary>
internal static class XlsxFutureFunctionPrefixer
{
    private const string FuturePrefix = "_xlfn.";
    private const string EtaPrefix = "_xleta.";

    private static readonly HashSet<string> FutureFunctions = new(StringComparer.OrdinalIgnoreCase)
    {
        "GROUPBY", "PIVOTBY", "PERCENTOF",
        "FORECAST.ETS", "FORECAST.ETS.CONFINT", "FORECAST.ETS.SEASONALITY", "FORECAST.ETS.STAT",
        // Excel stores the implicit-intersection @ of a dynamic-array workbook as _xlfn.SINGLE(...)
        // and a spill reference A1# as _xlfn.ANCHORARRAY(A1). ClosedXML does not prefix either, so a
        // re-saved =@TaxRate*A10 came back as =@SINGLE(TaxRate)*A10, an unknown function (#NAME?).
        "SINGLE", "ANCHORARRAY",
    };

    // Functions whose arguments may be eta-reduced lambdas.
    private static readonly HashSet<string> LambdaTakingFunctions = new(StringComparer.OrdinalIgnoreCase)
    {
        "GROUPBY", "PIVOTBY", "MAP", "REDUCE", "SCAN", "BYROW", "BYCOL", "MAKEARRAY",
    };

    // GROUPBY(A1:A3,B1:B3,HSTACK(SUM,AVERAGE)) passes several functions at once.
    private static readonly HashSet<string> FunctionVectorBuilders = new(StringComparer.OrdinalIgnoreCase)
    {
        "HSTACK", "VSTACK",
    };

    // Newer functions ClosedXML prefixes itself when it writes a formula. A formula ClosedXML
    // cannot parse is written directly instead, so these need their prefixes added here.
    private static readonly Dictionary<string, string> DirectWriteFunctionPrefixes = BuildDirectWritePrefixes();

    private static Dictionary<string, string> BuildDirectWritePrefixes()
    {
        var prefixes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in new[]
        {
            "LAMBDA", "LET", "MAP", "REDUCE", "SCAN", "BYROW", "BYCOL", "MAKEARRAY", "ISOMITTED",
            "SEQUENCE", "RANDARRAY", "UNIQUE", "XLOOKUP", "XMATCH", "TEXTSPLIT", "TEXTBEFORE", "TEXTAFTER",
            "VSTACK", "HSTACK", "TOCOL", "TOROW", "WRAPROWS", "WRAPCOLS", "TAKE", "DROP", "CHOOSEROWS",
            "CHOOSECOLS", "EXPAND", "ARRAYTOTEXT", "VALUETOTEXT", "IFS", "SWITCH", "MAXIFS", "MINIFS",
            "CONCAT", "TEXTJOIN", "XOR", "IFNA", "ANCHORARRAY", "SINGLE", "REGEXTEST", "REGEXEXTRACT",
            "REGEXREPLACE", "TRIMRANGE",
        })
            prefixes[name] = FuturePrefix;
        foreach (var name in new[] { "FILTER", "SORT", "SORTBY" })
            prefixes[name] = FuturePrefix + "_xlws.";
        return prefixes;
    }

    /// <summary>
    /// <see cref="AddPrefixes(string)"/> plus the prefixes ClosedXML would otherwise add, for a formula
    /// written straight into the file.
    /// </summary>
    public static string AddPrefixesForDirectWrite(string formula) => AddPrefixes(formula, directWrite: true);

    public static string AddPrefixes(string formula) => AddPrefixes(formula, directWrite: false);

    private static string AddPrefixes(string formula, bool directWrite)
    {
        if (string.IsNullOrEmpty(formula)) return formula;
        formula = WrapSpillReferences(formula);
        formula = AddParameterPrefixes(formula);

        var output = new StringBuilder(formula.Length + 16);
        // For each open parenthesis: does it belong to (or sit inside) a lambda-taking call?
        var lambdaContext = new Stack<bool>();
        int i = 0;
        while (i < formula.Length)
        {
            char ch = formula[i];
            if (ch == '"' || ch == '\'')
            {
                int end = SkipQuoted(formula, i);
                output.Append(formula, i, end - i);
                i = end;
                continue;
            }
            if (ch == '[')
            {
                int end = formula.IndexOf(']', i);
                end = end < 0 ? formula.Length : end + 1;
                output.Append(formula, i, end - i);
                i = end;
                continue;
            }
            if (ch == '(')
            {
                lambdaContext.Push(lambdaContext.Count > 0 && lambdaContext.Peek());
                output.Append(ch);
                i++;
                continue;
            }
            if (ch == ')')
            {
                if (lambdaContext.Count > 0) lambdaContext.Pop();
                output.Append(ch);
                i++;
                continue;
            }
            if (!IsIdentifierStart(ch) || (i > 0 && IsIdentifierPart(formula[i - 1])))
            {
                output.Append(ch);
                i++;
                continue;
            }

            int start = i;
            while (i < formula.Length && IsIdentifierPart(formula[i])) i++;
            var name = formula[start..i];
            int next = i;
            while (next < formula.Length && char.IsWhiteSpace(formula[next])) next++;
            bool isCall = next < formula.Length && formula[next] == '(';
            bool isSheetQualifier = next < formula.Length && formula[next] == '!';
            var bareName = StripPrefixes(name, out bool hadFuturePrefix, out bool hadEtaPrefix);

            if (isCall)
            {
                output.Append(hadFuturePrefix ? name
                    : FutureFunctions.Contains(bareName) ? FuturePrefix + name
                    : directWrite && DirectWriteFunctionPrefixes.TryGetValue(bareName, out var prefix) ? prefix + name
                    : name);
                output.Append(formula, i, next - i);
                output.Append('(');
                // Only the call's own arguments, and function vectors built with HSTACK/VSTACK in
                // them, can be eta-reduced functions. Inside LAMBDA, LET or any other call a bare
                // name such as row, value or n is a parameter or a name, not a function.
                bool insideLambdaCall = lambdaContext.Count > 0 && lambdaContext.Peek();
                lambdaContext.Push(LambdaTakingFunctions.Contains(bareName) ||
                    (insideLambdaCall && FunctionVectorBuilders.Contains(bareName)));
                i = next + 1;
                continue;
            }

            if (!isSheetQualifier && !hadEtaPrefix && !hadFuturePrefix &&
                lambdaContext.Count > 0 && lambdaContext.Peek() &&
                IsArgumentPosition(formula, start, next) &&
                !LooksLikeCellReference(bareName) &&
                !bareName.Equals("TRUE", StringComparison.OrdinalIgnoreCase) &&
                !bareName.Equals("FALSE", StringComparison.OrdinalIgnoreCase) &&
                BuiltInFunctions.TryGet(bareName.ToUpperInvariant(), out _))
            {
                output.Append(EtaPrefix).Append(name);
                continue;
            }

            output.Append(name);
        }
        return output.ToString();
    }

    private const string ParameterPrefix = "_xlpm.";

    private readonly record struct FormulaToken(int Start, int End, char Kind, string Text);

    /// <summary>
    /// Excel stores every LET and LAMBDA parameter, where it is declared and where it is used, as
    /// <c>_xlpm.name</c>: <c>LET(q,B2,q*2)</c> is saved as <c>_xlfn.LET(_xlpm.q,B2,_xlpm.q*2)</c>.
    /// Excel refuses to open a workbook whose LET or LAMBDA parameters are bare names.
    /// </summary>
    internal static string AddParameterPrefixes(string formula)
    {
        if (formula.IndexOf("LET", StringComparison.OrdinalIgnoreCase) < 0 &&
            formula.IndexOf("LAMBDA", StringComparison.OrdinalIgnoreCase) < 0)
            return formula;

        var tokens = TokenizeForParameters(formula);
        // Each declared parameter: its name and the token span where it is visible.
        var scopes = new List<(string Name, int From, int To)>();
        var declarations = new HashSet<int>();
        for (int t = 0; t + 1 < tokens.Count; t++)
        {
            if (tokens[t].Kind != 'n' || tokens[t + 1].Kind != '(')
                continue;
            var bare = StripPrefixes(tokens[t].Text, out _, out _);
            bool isLet = bare.Equals("LET", StringComparison.OrdinalIgnoreCase);
            if (!isLet && !bare.Equals("LAMBDA", StringComparison.OrdinalIgnoreCase))
                continue;

            // Split the call's arguments at its own top-level commas.
            var arguments = new List<(int From, int To)>();
            int depth = 0, argumentStart = t + 2, close = -1;
            for (int u = t + 2; u < tokens.Count; u++)
            {
                var kind = tokens[u].Kind;
                if (kind == '(') depth++;
                else if (kind == ')' && depth-- == 0) { arguments.Add((argumentStart, u)); close = u; break; }
                else if (kind == ',' && depth == 0) { arguments.Add((argumentStart, u)); argumentStart = u + 1; }
            }
            if (close < 0)
                continue;

            for (int a = 0; a < arguments.Count - 1; a++)
            {
                if (isLet && a % 2 == 1)
                    continue;
                var (from, to) = arguments[a];
                if (to - from != 1 || tokens[from].Kind != 'n')
                    continue;
                var declared = StripParameterPrefix(tokens[from].Text);
                declarations.Add(from);
                scopes.Add((declared, isLet ? to : t + 1, close));
            }
        }
        if (declarations.Count == 0)
            return formula;

        var output = new StringBuilder(formula.Length + 16 * declarations.Count);
        int written = 0;
        for (int t = 0; t < tokens.Count; t++)
        {
            var token = tokens[t];
            if (token.Kind != 'n' || token.Text.StartsWith(ParameterPrefix, StringComparison.OrdinalIgnoreCase))
                continue;
            bool isCall = t + 1 < tokens.Count && tokens[t + 1].Kind == '(';
            bool isParameter = declarations.Contains(t) ||
                (!isCall && scopes.Any(scope => t > scope.From && t < scope.To &&
                    scope.Name.Equals(token.Text, StringComparison.OrdinalIgnoreCase)));
            if (!isParameter)
                continue;
            output.Append(formula, written, token.Start - written).Append(ParameterPrefix);
            written = token.Start;
        }
        output.Append(formula, written, formula.Length - written);
        return output.ToString();
    }

    private static string StripParameterPrefix(string name) =>
        name.StartsWith(ParameterPrefix, StringComparison.OrdinalIgnoreCase) ? name[ParameterPrefix.Length..] : name;

    /// <summary>Names ('n'), parentheses and commas; quoted text, sheet names and brackets are skipped.</summary>
    private static List<FormulaToken> TokenizeForParameters(string formula)
    {
        var tokens = new List<FormulaToken>();
        int i = 0;
        while (i < formula.Length)
        {
            char ch = formula[i];
            if (ch is '"' or '\'')
            {
                i = SkipQuoted(formula, i);
                continue;
            }
            if (ch == '[')
            {
                int depth = 0;
                for (; i < formula.Length; i++)
                {
                    if (formula[i] == '[') depth++;
                    else if (formula[i] == ']' && --depth == 0) { i++; break; }
                }
                continue;
            }
            if (ch is '(' or ')' or ',')
            {
                tokens.Add(new FormulaToken(i, i + 1, ch, ch.ToString()));
                i++;
                continue;
            }
            if (IsIdentifierStart(ch) && (i == 0 || !IsIdentifierPart(formula[i - 1])))
            {
                int start = i;
                while (i < formula.Length && IsIdentifierPart(formula[i])) i++;
                int next = i;
                while (next < formula.Length && char.IsWhiteSpace(formula[next])) next++;
                // A sheet qualifier (Sheet1!A1) or a cell reference is never a parameter.
                var text = formula[start..i];
                bool isSheet = next < formula.Length && formula[next] == '!';
                bool afterSheet = start > 0 && formula[start - 1] == '!';
                tokens.Add(new FormulaToken(start, i, isSheet || afterSheet || LooksLikeCellReference(text) ? 'x' : 'n', text));
                continue;
            }
            if (char.IsDigit(ch))
            {
                // A number (or a row range such as 1:3) is not a name.
                while (i < formula.Length && (IsIdentifierPart(formula[i]))) i++;
                continue;
            }
            i++;
        }
        return tokens;
    }

    /// <summary>
    /// The spill operator has no file syntax: Excel stores <c>F1#</c> as <c>_xlfn.ANCHORARRAY(F1)</c>
    /// (and <c>F1#:G5</c> as <c>_xlfn.ANCHORARRAY(F1):G5</c>). Writing the bare <c>#</c> makes the
    /// whole file unreadable to Excel.
    /// </summary>
    internal static string WrapSpillReferences(string formula)
    {
        if (formula.IndexOf('#') < 0) return formula;

        var output = new StringBuilder(formula.Length + 24);
        int i = 0;
        while (i < formula.Length)
        {
            char ch = formula[i];
            if (ch == '"')
            {
                int end = SkipQuoted(formula, i);
                output.Append(formula, i, end - i);
                i = end;
                continue;
            }
            if (ch == '\'')
            {
                // A quoted sheet name; it stays in the output so a following reference can include it.
                int end = SkipQuoted(formula, i);
                output.Append(formula, i, end - i);
                i = end;
                continue;
            }
            if (ch == '[')
            {
                int depth = 0, end = i;
                for (; end < formula.Length; end++)
                {
                    if (formula[end] == '[') depth++;
                    else if (formula[end] == ']' && --depth == 0) break;
                }
                end = Math.Min(end + 1, formula.Length);
                output.Append(formula, i, end - i);
                i = end;
                continue;
            }
            if (ch == '#' && output.Length > 0 && IsIdentifierPart(output[^1]))
            {
                int refStart = FindReferenceStart(output);
                var reference = output.ToString(refStart, output.Length - refStart);
                output.Length = refStart;
                output.Append(FuturePrefix).Append("ANCHORARRAY(").Append(reference).Append(')');
                i++;
                continue;
            }
            output.Append(ch);
            i++;
        }
        return output.ToString();
    }

    private static int FindReferenceStart(StringBuilder text)
    {
        int start = text.Length;
        while (start > 0 && IsIdentifierPart(text[start - 1])) start--;
        if (start > 1 && text[start - 1] == '!')
        {
            int sheetEnd = start - 1;
            if (text[sheetEnd - 1] == '\'')
            {
                // Back over a quoted sheet name, where '' is an escaped quote.
                int j = sheetEnd - 2;
                while (j >= 0)
                {
                    if (text[j] == '\'')
                    {
                        if (j > 0 && text[j - 1] == '\'') { j -= 2; continue; }
                        break;
                    }
                    j--;
                }
                start = Math.Max(j, 0);
            }
            else
            {
                start = sheetEnd;
                while (start > 0 && IsIdentifierPart(text[start - 1])) start--;
            }
        }
        return start;
    }

    private static string StripPrefixes(string name, out bool hadFuturePrefix, out bool hadEtaPrefix)
    {
        hadFuturePrefix = false;
        hadEtaPrefix = false;
        var bare = name;
        if (bare.StartsWith(FuturePrefix, StringComparison.OrdinalIgnoreCase))
        {
            hadFuturePrefix = true;
            bare = bare[FuturePrefix.Length..];
        }
        if (bare.StartsWith("_xlws.", StringComparison.OrdinalIgnoreCase))
        {
            hadFuturePrefix = true;
            bare = bare["_xlws.".Length..];
        }
        if (bare.StartsWith(EtaPrefix, StringComparison.OrdinalIgnoreCase))
        {
            hadEtaPrefix = true;
            bare = bare[EtaPrefix.Length..];
        }
        return bare;
    }

    // An eta-reduced function stands alone as an argument: right after '(' or ',' and before ',' or ')'.
    private static bool IsArgumentPosition(string formula, int start, int next)
    {
        int before = start - 1;
        while (before >= 0 && char.IsWhiteSpace(formula[before])) before--;
        bool openedArgument = before >= 0 && formula[before] is '(' or ',';
        bool closesArgument = next < formula.Length && formula[next] is ',' or ')';
        return openedArgument && closesArgument;
    }

    // LOG10 is both a function and a cell; as a bare argument Excel reads it as the cell.
    private static bool LooksLikeCellReference(string name)
    {
        int letters = 0;
        while (letters < name.Length && char.IsLetter(name[letters])) letters++;
        if (letters is 0 or > 3 || letters == name.Length) return false;
        for (int i = letters; i < name.Length; i++)
            if (!char.IsDigit(name[i])) return false;
        return true;
    }

    private static int SkipQuoted(string formula, int start)
    {
        char quote = formula[start];
        int i = start + 1;
        while (i < formula.Length)
        {
            if (formula[i] == quote)
            {
                if (i + 1 < formula.Length && formula[i + 1] == quote)
                {
                    i += 2;
                    continue;
                }
                return i + 1;
            }
            i++;
        }
        return formula.Length;
    }

    private static bool IsIdentifierStart(char ch) => char.IsLetter(ch) || ch == '_' || ch == '\\';

    private static bool IsIdentifierPart(char ch) => char.IsLetterOrDigit(ch) || ch is '_' or '.' or '\\' or '$';
}
