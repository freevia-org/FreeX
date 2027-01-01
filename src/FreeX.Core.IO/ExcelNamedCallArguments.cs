using System.Reflection;
using NPOI.HSSF.Record;
using NPOI.HSSF.Record.Aggregates;
using NPOI.HSSF.UserModel;
using NPOI.SS.Formula;
using NPOI.SS.Formula.PTG;

namespace FreeX.Core.IO;

/// <summary>
/// A function Excel calls by name in an .xls (_xlfn.SUMIFS, a user-defined function) is a PtgName
/// followed by its arguments and PtgFuncVar 255. NPOI gives the name and the references passed to
/// it value class, which Excel shows as SUMIFS(@B1:B3,...) and calculates as #VALUE!; Excel stores
/// them as reference class, leaving each function to take a reference or a value as it needs.
/// NPOI also gives an array constant ({1,2;3,4}) reference class, which Excel reads as #N/A:
/// Excel stores it as array class.
/// </summary>
internal static class ExcelNamedCallArguments
{
    /// <summary>Sets the classes in place; true when one changed.</summary>
    public static bool UseReferenceClass(Ptg[] tokens)
    {
        var operands = new Stack<int>(); // the first token of each operand on the stack
        var changed = UseArrayClass(tokens);
        for (var index = 0; index < tokens.Length; index++)
        {
            switch (tokens[index])
            {
                case MemAreaPtg or MemErrPtg or MemFuncPtg:
                    return changed; // a reference subexpression, which no FreeX save writes
                case AttrPtg attr:
                    if (attr.IsSum)
                    {
                        if (operands.Count == 0)
                            return changed;
                        // SUM of one argument takes a reference.
                        changed |= UseReferenceResult(tokens[index - 1]);
                    }
                    continue; // SUM of one argument keeps its operand; IF, CHOOSE and spaces change nothing
                case ParenthesisPtg:
                    continue;
                case OperationPtg operation:
                    var count = operation.NumberOfOperands;
                    if (operands.Count < count)
                        return changed;
                    var starts = new int[count];
                    for (var argument = count - 1; argument >= 0; argument--)
                        starts[argument] = operands.Pop();
                    // A call by name passed where a function takes a reference, as SUM(_xlfn.IFS(...)),
                    // gives one, as Excel stores it; value class would be shown as SUM(@IFS(...)).
                    if (operation is AbstractFunctionPtg { FunctionIndex: not 255 } function)
                    {
                        for (var argument = 0; argument < count; argument++)
                        {
                            var end = argument + 1 < count ? starts[argument + 1] : index;
                            if (function.GetParameterClass(argument) == Ptg.CLASS_REF)
                                changed |= UseReferenceResult(tokens[end - 1]);
                        }
                    }

                    if (operation is FuncVarPtg { FunctionIndex: 255 } && count > 0)
                    {
                        for (var argument = 0; argument < count; argument++)
                        {
                            var end = argument + 1 < count ? starts[argument + 1] : index;
                            if (end - starts[argument] == 1 && IsReference(tokens[starts[argument]]) &&
                                tokens[starts[argument]].PtgClass != Ptg.CLASS_REF)
                            {
                                tokens[starts[argument]].PtgClass = Ptg.CLASS_REF;
                                changed = true;
                            }
                        }
                    }
                    operands.Push(count > 0 ? starts[0] : index);
                    continue;
                default:
                    operands.Push(index);
                    continue;
            }
        }
        return changed;
    }

    private static bool UseArrayClass(Ptg[] tokens)
    {
        var changed = false;
        foreach (var constant in tokens.OfType<ArrayPtg>().Where(constant => constant.PtgClass == Ptg.CLASS_REF))
        {
            constant.PtgClass = Ptg.CLASS_ARRAY;
            changed = true;
        }
        return ExcelArrayConstantJumps.Fix(tokens) | changed;
    }

    public static void UseReferenceClass(NameRecord? name)
    {
        if (name?.NameDefinition is { Length: > 0 } tokens && UseReferenceClass(tokens))
            name.NameDefinition = tokens;
    }

    private static bool UseReferenceResult(Ptg last)
    {
        if (last is not FuncVarPtg { FunctionIndex: 255 } call || call.PtgClass == Ptg.CLASS_REF)
            return false;
        call.PtgClass = Ptg.CLASS_REF;
        return true;
    }

    private static bool IsReference(Ptg token) =>
        token is RefPtgBase or AreaPtgBase or NamePtg or NameXPtg;
}

/// <summary>
/// The values of an array constant follow the formula's tokens, so the jumps of IF and its skips
/// pass only the constant's 8-byte token. NPOI counts its values too, and Excel then jumps into the
/// middle of the formula and shows #N/A, as for =IF(A1&gt;5,{1},{"no"}).
/// </summary>
internal static class ExcelArrayConstantJumps
{
    /// <summary>Sets the jumps in place; true when one changed.</summary>
    public static bool Fix(Ptg[] tokens)
    {
        if (!tokens.Any(token => token is ArrayPtg) || !tokens.Any(token => token is AttrPtg { IsOptimizedIf: true } or AttrPtg { IsSkip: true }))
            return false;

        // Where each token starts, as NPOI counts and as Excel counts.
        var counted = new int[tokens.Length + 1];
        var stored = new int[tokens.Length + 1];
        for (var index = 0; index < tokens.Length; index++)
        {
            counted[index + 1] = counted[index] + tokens[index].Size;
            stored[index + 1] = stored[index] + (tokens[index] is ArrayPtg ? ArrayPtg.PLAIN_TOKEN_SIZE : tokens[index].Size);
        }

        var changed = false;
        for (var index = 0; index < tokens.Length; index++)
        {
            if (tokens[index] is not AttrPtg attr || !(attr.IsOptimizedIf || attr.IsSkip))
                continue;
            // A skip jumps one byte further than it says.
            var extra = attr.IsSkip ? 1 : 0;
            var target = Array.IndexOf(counted, counted[index + 1] + attr.Data + extra, index + 1);
            if (target < 0)
                continue; // not at a token: left as NPOI wrote it
            var data = stored[target] - stored[index + 1] - extra;
            if (data != attr.Data)
            {
                attr.Data = (short)data;
                changed = true;
            }
        }
        return changed;
    }
}
