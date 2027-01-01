using NPOI.SS.Formula.PTG;

namespace FreeX.Core.IO;

/// <summary>
/// In a plain (not array) formula, Excel stores a reference passed where a function takes a single
/// value, as the B1:B3 in SUM(PV(B1:B3,...)), as value class: Excel then takes the one cell in the
/// formula's row or column (implicit intersection, shown as @B1:B3). NPOI gives such a reference
/// reference class when the function is itself inside one that takes a reference, such as SUM, and
/// gives every argument of a function called by name (_xlfn.DECIMAL) reference class. Excel then
/// evaluated the whole range: SUM(PV(B1:B3,...)) showed -8.37 where Excel's own file shows #VALUE!.
/// Inside an argument that takes an array (SUMPRODUCT) Excel evaluates the whole range, so those
/// references are left as they are. Where NPOI gives a value and Excel a reference (LINEST's
/// last arguments), the reference is used.
/// </summary>
internal static class ExcelValueParameters
{
    // Which arguments Excel 365 stores as value class in a plain formula, as it saved
    // =SUM(F(B1:B3,B1:B3,...)) for each function to an .xls: V for a value, R for a reference or
    // an array. An argument past the last listed is taken like the last. For a function not
    // listed, NPOI's own parameter classes are used.
    private static readonly Dictionary<string, string> ExcelClasses = (
        "FILTERXML:VV IFERROR:VR IFNA:VR " +
        "ABS:V ACOS:V ACOSH:V ACOT:V ACOTH:V ADDRESS:VVVVV AGGREGATE:VVRRR AND:RRRRR ARABIC:V AREAS:R " +
        "ARRAYTOTEXT:RV ASC:V ASIN:V ASINH:V ATAN:V ATAN2:VV ATANH:V AVEDEV:RRRRR AVERAGE:RRRRR " +
        "AVERAGEIF:RVR AVERAGEIFS:RRVRV BAHTTEXT:V BASE:VVV BETA.DIST:VVVVV BETA.INV:VVVVV BETADIST:VVVVV " +
        "BETAINV:VVVVV BINOM.DIST:VVVV BINOM.DIST.RANGE:VVVV BINOM.INV:VVV BINOMDIST:VVVV BITAND:VV " +
        "BITLSHIFT:VV BITOR:VV BITRSHIFT:VV BITXOR:VV BYCOL:RV BYROW:RV CEILING:VV CEILING.MATH:VVV " +
        "CEILING.PRECISE:VV CHAR:V CHIDIST:VV CHIINV:VV CHISQ.DIST:VVV CHISQ.DIST.RT:VV CHISQ.INV:VV " +
        "CHISQ.INV.RT:VV CHISQ.TEST:RR CHITEST:RR CHOOSE:VRRRR CHOOSECOLS:RVVVV CHOOSEROWS:RVVVV CLEAN:V " +
        "CODE:V COLUMNS:R COMBIN:VV COMBINA:VV CONCAT:RRRRR CONFIDENCE:VVV CONFIDENCE.NORM:VVV " +
        "CONFIDENCE.T:VVV CORREL:RR COS:V COSH:V COT:V COTH:V COUNT:RRRRR COUNTA:RRRRR COUNTIFS:RVRV " +
        "COVAR:RR COVARIANCE.P:RR COVARIANCE.S:RR CRITBINOM:VVV CSC:V CSCH:V CUBEKPIMEMBER:VVVV " +
        "CUBEMEMBER:VRV CUBEMEMBERPROPERTY:VVV CUBERANKEDMEMBER:VVVV CUBESET:VRVVV CUBESETCOUNT:V " +
        "CUBEVALUE:VRRRR DATE:VVV DATEVALUE:V DAVERAGE:RRR DAY:V DAYS:VV DAYS360:VVV DB:VVVVV DBCS:V " +
        "DCOUNT:RRR DCOUNTA:RRR DDB:VVVVV DECIMAL:VV DETECTLANGUAGE:V DGET:RRR DMAX:RRR DMIN:RRR DOLLAR:VV " +
        "DPRODUCT:RRR DROP:RVV DSTDEV:RRR DSTDEVP:RRR DSUM:RRR DVAR:RRR DVARP:RRR ECMA.CEILING:VV " +
        "ENCODEURL:V ERF.PRECISE:R ERFC.PRECISE:R ERROR.TYPE:V EVEN:V EXACT:VV EXP:V EXPAND:RVVV " +
        "EXPON.DIST:VVV EXPONDIST:VVV F.DIST:VVVV F.DIST.RT:VVV F.INV:VVV F.INV.RT:VVV F.TEST:RR FACT:V " +
        "FDIST:VVV FIELDVALUE:VV FILTER:RRV FIND:VVV FINDB:VVV FINV:VVV FISHER:V FISHERINV:V FIXED:VVV " +
        "FLOOR:VV FLOOR.MATH:VVV FLOOR.PRECISE:VV FORECAST:VRR FORECAST.ETS:VRRVV FORECAST.ETS.CONFINT:VRRVV " +
        "FORECAST.ETS.SEASONALITY:RRVV FORECAST.ETS.STAT:RRVVV FORECAST.LINEAR:VRR FREQUENCY:RR FTEST:RR " +
        "FV:VVVVV GAMMA:V GAMMA.DIST:VVVV GAMMA.INV:VVV GAMMADIST:VVVV GAMMAINV:VVV GAMMALN:V " +
        "GAMMALN.PRECISE:V GAUSS:V GROUPBY:RRRVV GROWTH:RRRR HLOOKUP:VRVV HOUR:V HSTACK:RRRRR " +
        "HYPGEOM.DIST:VVVVV HYPGEOMDIST:VVVV IF:VRR IFS:VRVR IMAGE:VVVVV IMCOSH:R IMCOT:R IMCSC:R IMCSCH:R " +
        "IMSEC:R IMSECH:R IMSINH:R IMTAN:R INDEX:RVVV INDIRECT:VV INFO:V INT:V INTERCEPT:RR IPMT:VVVVV " +
        "IRR:RV ISBLANK:V ISERR:V ISERROR:V ISLOGICAL:V ISNA:V ISNONTEXT:V ISNUMBER:V ISO.CEILING:VV " +
        "ISOWEEKNUM:V ISREF:R ISTEXT:V LEFT:VV LEFTB:VV LEN:V LENB:V LINEST:RRRR LN:V LOG:VV LOG10:V " +
        "LOGEST:RRRR LOGINV:VVV LOGNORM.DIST:VVVV LOGNORM.INV:VVV LOGNORMDIST:VVV LOOKUP:VRR LOWER:V " +
        "MAKEARRAY:VVR MAP:RRRRR MATCH:VRR MAX:RRRRR MAXIFS:RRVRV MDETERM:R MEDIAN:RRRRR MID:VVV MIDB:VVV " +
        "MIN:RRRRR MINIFS:RRVRV MINUTE:V MINVERSE:R MIRR:RVV MMULT:RR MOD:VV MODE.MULT:RRRRR MODE.SNGL:RRRRR " +
        "MONTH:V MUNIT:V N:R NEGBINOM.DIST:VVVV NEGBINOMDIST:VVV NETWORKDAYS.INTL:RRVR NORM.DIST:VVVV " +
        "NORM.INV:VVV NORM.S.DIST:VV NORM.S.INV:V NORMDIST:VVVV NORMINV:VVV NORMSDIST:V NORMSINV:V NOT:V " +
        "NPER:VVVVV NPV:VRRRR NUMBERVALUE:VVV ODD:V OFFSET:RVVVV OR:RRRRR PDURATION:VVV PEARSON:RR " +
        "PERCENTILE.EXC:RV PERCENTILE.INC:RV PERCENTOF:RR PERCENTRANK.EXC:RVV PERCENTRANK.INC:RVV PERMUT:VV " +
        "PERMUTATIONA:VV PHI:V PIVOTBY:RRRRV PMT:VVVVV POISSON:VVV POISSON.DIST:VVV PPMT:VVVVV PRODUCT:RRRRR " +
        "PROPER:V PV:VVVVV QUARTILE.EXC:RV QUARTILE.INC:RV RANDARRAY:VVVVV RANK:VRV RATE:VVVVV REDUCE:RRV " +
        "REGEXEXTRACT:VVVV REGEXREPLACE:VVVVV REGEXTEST:VVV REPLACE:VVVV REPLACEB:VVVV REPT:VV RIGHT:VV " +
        "RIGHTB:VV ROUND:VV ROUNDDOWN:VV ROUNDUP:VV ROWS:R RRI:VVV RSQ:RR RTD:VVVVV SCAN:RRV SEARCH:VVV " +
        "SEARCHB:VVV SEC:V SECH:V SECOND:V SEQUENCE:VVVV SHEET:R SHEETS:R SIGN:V SIN:V SINH:V SKEW.P:RRRRR " +
        "SLN:VVV SLOPE:RR SORT:RRRV SORTBY:RRVRV SQRT:V STANDARDIZE:VVV STDEV:RRRRR STDEV.P:RRRRR " +
        "STDEV.S:RRRRR STDEVP:RRRRR STEYX:RR STOCKHISTORY:VVVVV SUBSTITUTE:VVVV SUM:RRRRR SUMIFS:RRVRV " +
        "SUMPRODUCT:RRRRR SUMX2MY2:RR SUMX2PY2:RR SUMXMY2:RR SWITCH:VVRVR SYD:VVVV T:R T.DIST:VVV " +
        "T.DIST.2T:VV T.DIST.RT:VV T.INV:VV T.INV.2T:VV T.TEST:RRVV TAKE:RVV TAN:V TANH:V TDIST:VVV TEXT:VV " +
        "TEXTAFTER:VVVVV TEXTBEFORE:VVVVV TEXTJOIN:RVRRR TEXTSPLIT:VVVVV TIME:VVV TIMEVALUE:V TOCOL:RVV " +
        "TOROW:RVV TRANSLATE:VVV TRANSPOSE:V TREND:RRRR TRIM:V TRIMRANGE:RVV TRUNC:VV TYPE:V UNICHAR:V " +
        "UNICODE:V UNIQUE:RVV UPPER:V USDOLLAR:VV VALUE:V VALUETOTEXT:VV VAR:RRRRR VAR.P:RRRRR VAR.S:RRRRR " +
        "VARP:RRRRR VDB:VVVVV VLOOKUP:VRVV VSTACK:RRRRR WEEKDAY:VV WEIBULL:VVVV WEIBULL.DIST:VVVV " +
        "WORKDAY.INTL:RRVR WRAPCOLS:RVV WRAPROWS:RVV XLOOKUP:VRRRV XMATCH:VRVV XOR:RRRRR YEAR:V Z.TEST:RVV")
        .Split(' ', StringSplitOptions.RemoveEmptyEntries)
        .Select(entry => entry.Split(':'))
        .ToDictionary(entry => entry[0], entry => entry[1], StringComparer.OrdinalIgnoreCase);

    // Functions called by name that Excel stores as giving a value, not a reference, where a
    // reference is taken: SUM(@IFERROR(...)) in Excel 365.
    private static readonly HashSet<string> ValueResults = new(["FILTERXML", "IFERROR", "IFNA"], StringComparer.OrdinalIgnoreCase);

    private sealed record Node(Ptg Token, Node[] Arguments);

    /// <summary>
    /// Sets the classes in place; true when one changed. <paramref name="calledName"/> gives the
    /// function name a by-name call's first token refers to (_xlfn.DECIMAL), or null.
    /// </summary>
    public static bool UseValueClass(Ptg[] tokens, Func<Ptg, string?> calledName) =>
        BuildTree(tokens) is { } root && Walk(root, forcedArray: false, calledName);

    /// <summary>
    /// Whether a formula Excel 365 evaluates as a dynamic array gives another result as a plain
    /// .xls formula, so that Excel's own .xls save makes it an array formula ({=SUM(LEN(A1:A3))}):
    /// a range, or a name that may be one, where a value is taken (an operator's operand, a value
    /// argument, the whole formula), or ROW or COLUMN of a range. A plain formula would take such
    /// a range for its own row only. =A1+B1, =SUM(A1:A3) and =VLOOKUP(2,A1:B3,2,FALSE) stay plain,
    /// as Excel keeps them. <paramref name="isRange"/> says whether a name token may stand for more
    /// than one cell; it is also asked about a cell in another sheet, which may stand for a name in
    /// a linked workbook. True also for a formula whose tokens cannot be read, which an array keeps as it is.
    /// </summary>
    public static bool NeedsArray(Ptg[] tokens, Func<Ptg, string?> calledName, Func<Ptg, bool> isRange) =>
        // The token that marks a reference subexpression (B1:B2 B1:B3) has no operand of its own.
        BuildTree(tokens.Where(token => token is not (MemAreaPtg or MemErrPtg or MemFuncPtg)).ToArray()) is not { } root ||
        TakesArray(root, Context.Value, calledName, isRange);

    private enum Context { Value, Reference, Array }

    private static bool TakesArray(Node node, Context context, Func<Ptg, string?> calledName, Func<Ptg, bool> isRange)
    {
        switch (node.Token)
        {
            case AreaPtgBase or Area3DPtg or AreaNPtg:
                return context == Context.Value;
            case NamePtg or NameXPtg or Ref3DPtg:
                return context == Context.Value && isRange(node.Token);
            case IntersectionPtg:
                // Excel keeps an intersection plain (=B1:B3 B2, =IF(B1>0,B1:B3 B2,0)): it is
                // one cell wherever a value is taken.
                return node.Arguments.Any(argument => TakesArray(argument, Context.Reference, calledName, isRange));
            case RangePtg or UnionPtg:
                // A range made by an operator (A1:B1:C3) is taken as a reference.
                return context == Context.Value ||
                    node.Arguments.Any(argument => TakesArray(argument, Context.Reference, calledName, isRange));
            case ParenthesisPtg:
                return TakesArray(node.Arguments[0], context, calledName, isRange);
            case AttrPtg:
                // SUM of one argument, which takes a reference.
                return TakesArray(node.Arguments[0], Context.Reference, calledName, isRange);
            case AbstractFunctionPtg function:
            {
                var byName = function.FunctionIndex == 255;
                // A function neither Excel nor the workbook defines (=MYUDF(B1), =1+MYUDF(1)): Excel
                // cannot know what it takes or gives, and makes the formula an array. An add-in's
                // function (EOMONTH in an .xls) is a name in a linked workbook, not one of these.
                if (byName && node.Arguments.Length > 0 && node.Arguments[0].Token is NamePtg &&
                    calledName(node.Arguments[0].Token) is { } called &&
                    !called.StartsWith("_xl", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

                var name = FunctionName(node, calledName);
                if (name is "ROW" or "COLUMN" && node.Arguments.Length == 1 &&
                    node.Arguments[0].Token is AreaPtgBase or Area3DPtg or NamePtg or NameXPtg)
                {
                    return true;
                }

                var classes = name is not null && ExcelClasses.TryGetValue(name, out var known) ? known : null;
                for (var index = byName ? 1 : 0; index < node.Arguments.Length; index++)
                {
                    var argument = byName ? index - 1 : index;
                    var argumentContext = classes is not null
                        ? classes[Math.Min(argument, classes.Length - 1)] == 'V' ? Context.Value : Context.Reference
                        : byName
                            ? Context.Reference
                            : function.GetParameterClass(argument) switch
                            {
                                Ptg.CLASS_VALUE => Context.Value,
                                Ptg.CLASS_ARRAY => Context.Array,
                                _ => Context.Reference,
                            };
                    if (TakesArray(node.Arguments[index], argumentContext, calledName, isRange))
                        return true;
                }

                return false;
            }
            case OperationPtg:
                // An operator takes values: a range there is evaluated as an array.
                return node.Arguments.Any(argument => TakesArray(argument, Context.Value, calledName, isRange));
            default:
                return false;
        }
    }

    private static Node? BuildTree(Ptg[] tokens)
    {
        var stack = new Stack<Node>();
        foreach (var token in tokens)
        {
            switch (token)
            {
                case MemAreaPtg or MemErrPtg or MemFuncPtg:
                    return null; // a reference subexpression: left as NPOI writes it
                case AttrPtg { IsSum: false }:
                    continue; // IF, CHOOSE and their jumps, spaces, volatile: no operand of their own
                case AttrPtg:
                    if (!TryPush(stack, token, 1))
                        return null;
                    continue; // SUM of one argument, which takes a reference
                case ParenthesisPtg:
                    if (!TryPush(stack, token, 1))
                        return null;
                    continue;
                case OperationPtg operation:
                    if (!TryPush(stack, token, operation.NumberOfOperands))
                        return null;
                    continue;
                default:
                    stack.Push(new Node(token, []));
                    continue;
            }
        }
        return stack.Count == 1 ? stack.Pop() : null;
    }

    private static bool TryPush(Stack<Node> stack, Ptg token, int count)
    {
        if (stack.Count < count)
            return false;
        var arguments = new Node[count];
        for (var argument = count - 1; argument >= 0; argument--)
            arguments[argument] = stack.Pop();
        stack.Push(new Node(token, arguments));
        return true;
    }

    // The function's name without Excel's _xlfn. and _xlws. prefixes; null for an operator.
    private static string? FunctionName(Node node, Func<Ptg, string?> calledName)
    {
        var name = node.Token switch
        {
            AbstractFunctionPtg { FunctionIndex: 255 } => node.Arguments.Length > 0 ? calledName(node.Arguments[0].Token) : null,
            AbstractFunctionPtg function => function.Name,
            _ => null,
        };
        foreach (var prefix in new[] { "_xlfn.", "_xlws." })
        {
            if (name?.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) == true)
                name = name[prefix.Length..];
        }
        return name;
    }

    private static bool Walk(Node node, bool forcedArray, Func<Ptg, string?> calledName)
    {
        var function = node.Token as AbstractFunctionPtg;
        // A call by name: the first operand names the function, the rest are its arguments.
        var byName = function is { FunctionIndex: 255 };
        var name = FunctionName(node, calledName);
        var classes = name is not null && ExcelClasses.TryGetValue(name, out var known) ? known : null;

        var changed = false;
        for (var index = 0; index < node.Arguments.Length; index++)
        {
            var child = node.Arguments[index];
            var childForced = forcedArray;
            if (function is not null && !(byName && index == 0))
            {
                var argument = byName ? index - 1 : index;
                bool takesValue;
                if (classes is not null)
                    takesValue = classes[Math.Min(argument, classes.Length - 1)] == 'V';
                else if (byName)
                    takesValue = false; // unknown: left as ExcelNamedCallArguments sets it
                else
                    takesValue = function.GetParameterClass(argument) == Ptg.CLASS_VALUE;
                childForced |= !byName && !takesValue && function.GetParameterClass(argument) == Ptg.CLASS_ARRAY;
                if (takesValue && !childForced && child.Arguments.Length == 0 &&
                    child.Token is RefPtgBase or AreaPtgBase or NamePtg or NameXPtg && child.Token.PtgClass != Ptg.CLASS_VALUE)
                {
                    child.Token.PtgClass = Ptg.CLASS_VALUE;
                    changed = true;
                }
                // NPOI gives a value where Excel takes a reference, as in LINEST's last arguments.
                else if (classes is not null && !takesValue && !childForced && child.Arguments.Length == 0 &&
                    child.Token is RefPtgBase or AreaPtgBase or NamePtg or NameXPtg && child.Token.PtgClass == Ptg.CLASS_VALUE)
                {
                    child.Token.PtgClass = Ptg.CLASS_REF;
                    changed = true;
                }
            }
            if ((function is not null || node.Token is AttrPtg { IsSum: true }) && !childForced && child.Token is FuncVarPtg { FunctionIndex: 255 } call &&
                call.PtgClass != Ptg.CLASS_VALUE && FunctionName(child, calledName) is { } calledFunction &&
                ValueResults.Contains(calledFunction))
            {
                call.PtgClass = Ptg.CLASS_VALUE;
                changed = true;
            }
            changed |= Walk(child, childForced, calledName);
        }
        return changed;
    }
}
