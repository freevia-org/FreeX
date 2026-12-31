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
/// </summary>
internal static class ExcelNamedCallArguments
{
    private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;

    private static readonly FieldInfo? SharedValuesField = typeof(FormulaRecordAggregate).GetField("_sharedValueManager", Private);
    private static readonly FieldInfo? ArrayFormulaField = typeof(ArrayRecord).GetField("_formula", Private);

    /// <summary>Sets the classes in place; true when one changed.</summary>
    public static bool UseReferenceClass(Ptg[] tokens)
    {
        var operands = new Stack<int>(); // the first token of each operand on the stack
        var changed = false;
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

    public static void UseReferenceClass(NameRecord? name)
    {
        if (name?.NameDefinition is { Length: > 0 } tokens && UseReferenceClass(tokens))
            name.NameDefinition = tokens;
    }

    /// <summary>An array formula's tokens are kept in its ARRAY record.</summary>
    public static void UseReferenceClass(HSSFCell? anchor)
    {
        if (anchor?.CellValueRecord is not FormulaRecordAggregate formula ||
            SharedValuesField?.GetValue(formula) is not { } sharedValues ||
            ArrayFormulaField is null)
        {
            return;
        }

        var record = formula.FormulaRecord;
        var array = sharedValues.GetType().GetMethod("GetArrayRecord")?.Invoke(sharedValues, [record.Row, record.Column]) as ArrayRecord;
        if (array is null)
            return;
        var tokens = array.FormulaTokens;
        if (UseReferenceClass(tokens))
            ArrayFormulaField.SetValue(array, NPOI.SS.Formula.Formula.Create(tokens));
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
