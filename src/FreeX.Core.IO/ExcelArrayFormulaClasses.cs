using System.Reflection;
using NPOI.HSSF.Record;
using NPOI.HSSF.Record.Aggregates;
using NPOI.HSSF.UserModel;
using NPOI.SS.Formula;
using NPOI.SS.Formula.Function;
using NPOI.SS.Formula.PTG;

namespace FreeX.Core.IO;

/// <summary>
/// The token classes of an array formula (Ctrl+Shift+Enter, or a spill) in an .xls, as Excel
/// writes them. The class decides how Excel evaluates each reference and call: a value-class
/// B1:B3 is one cell of it, an array-class B1:B3 all three. NPOI gives many of them the classes
/// of an ordinary formula, so Excel worked out {=SUM(IF(B1:B3>1,B1:B3))} as 0 and
/// {=SUM(IFERROR(B1:B4,0))} as #DIV/0!.
/// </summary>
/// <remarks>
/// Excel's rules, read from the files it writes:
/// <list type="bullet">
/// <item>The formula itself, and the operands of operators outside any call, are value class.</item>
/// <item>Inside a call, each argument takes the class the function gives that argument (the
/// table): reference arguments stay references, and most value arguments become arrays. A few
/// value arguments stay values (VLOOKUP's lookup value, SEQUENCE's sizes).</item>
/// <item>The operands of an operator inside a call are arrays, unless the argument is a reference.</item>
/// <item>A call inside a call is an array, unless the function returns a reference (IF, INDEX,
/// OFFSET, XLOOKUP...), which stays one.</item>
/// </list>
/// </remarks>
internal static partial class ExcelArrayFormulaClasses
{
    private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly FieldInfo? SharedValuesField = typeof(FormulaRecordAggregate).GetField("_sharedValueManager", Private);
    private static readonly FieldInfo? ArrayFormulaField = typeof(ArrayRecord).GetField("_formula", Private);

    private sealed class Node
    {
        public required Ptg Token { get; init; }
        public List<Node> Arguments { get; } = [];
    }

    /// <summary>Sets the classes of an array formula's tokens in place; false when the formula has
    /// a token the rules do not cover, and nothing was changed.</summary>
    public static bool Apply(Ptg[] tokens, Func<int, string?> nameAt)
    {
        if (Parse(tokens) is not { } root)
            return false;
        var classes = new Dictionary<Ptg, byte>(ReferenceEqualityComparer.Instance);
        AssignRoot(root, classes, nameAt);
        foreach (var (token, tokenClass) in classes)
            token.PtgClass = tokenClass;
        return true;
    }

    /// <summary>An array formula's tokens are kept in its ARRAY record.</summary>
    public static void Apply(HSSFCell? anchor, HSSFWorkbook workbook) =>
        Update(anchor, tokens => Apply(tokens, index => index >= 0 && index < workbook.NumberOfNames ? workbook.GetNameAt(index).NameName : null));

    /// <summary>Changes the tokens in the ARRAY record of the array anchored at the cell; false when
    /// there is none, or <paramref name="change"/> changed nothing.</summary>
    public static bool Update(HSSFCell? anchor, Func<Ptg[], bool> change)
    {
        if (anchor?.CellValueRecord is not FormulaRecordAggregate formula ||
            SharedValuesField?.GetValue(formula) is not { } sharedValues ||
            ArrayFormulaField is null)
        {
            return false;
        }

        var record = formula.FormulaRecord;
        if (sharedValues.GetType().GetMethod("GetArrayRecord")?.Invoke(sharedValues, [record.Row, record.Column]) is not ArrayRecord array)
            return false;
        var tokens = array.FormulaTokens;
        if (!change(tokens))
            return false;
        ArrayFormulaField.SetValue(array, NPOI.SS.Formula.Formula.Create(tokens));
        return true;
    }

    private static Node? Parse(Ptg[] tokens)
    {
        var stack = new Stack<Node>();
        foreach (var token in tokens)
        {
            switch (token)
            {
                case MemAreaPtg or MemErrPtg or MemFuncPtg or ExpPtg or TblPtg:
                    return null;
                case AttrPtg { IsSum: true } sum:
                    if (stack.Count == 0)
                        return null;
                    var summed = new Node { Token = sum };
                    summed.Arguments.Add(stack.Pop());
                    stack.Push(summed);
                    break;
                case AttrPtg:
                case ParenthesisPtg:
                    break; // IF, CHOOSE, skips and spaces leave the stack as it is
                case OperationPtg operation:
                    var count = operation.NumberOfOperands;
                    if (stack.Count < count)
                        return null;
                    var node = new Node { Token = operation };
                    var arguments = new Node[count];
                    for (var argument = count - 1; argument >= 0; argument--)
                        arguments[argument] = stack.Pop();
                    node.Arguments.AddRange(arguments);
                    stack.Push(node);
                    break;
                case OperandPtg or ScalarConstantPtg or ArrayPtg:
                    stack.Push(new Node { Token = token });
                    break;
                default:
                    return null;
            }
        }
        return stack.Count == 1 ? stack.Pop() : null;
    }

    // The formula itself: a call is value class with its arguments worked out as in an array; the
    // operands of an operator at the top are values ({=B1:B3*2} keeps B1:B3 a value), and a call
    // under such an operator is worked out as the formula itself would be ({=1+SUM(IFERROR(...))}).
    private static void AssignRoot(Node node, Dictionary<Ptg, byte> classes, Func<int, string?> nameAt)
    {
        switch (node.Token)
        {
            case AbstractFunctionPtg function:
                classes[function] = Ptg.CLASS_VALUE;
                AssignArguments(function, node, inArray: true, classes, nameAt);
                return;
            case AttrPtg:
                AssignArguments(null, node, inArray: true, classes, nameAt);
                return;
            case OperationPtg and not (RangePtg or UnionPtg or IntersectionPtg):
                foreach (var operand in node.Arguments)
                    AssignRoot(operand, classes, nameAt);
                return;
            default:
                Assign(node, 'V', inArray: false, classes, nameAt);
                return;
        }
    }

    // A node in an argument of class argumentClass ('R', 'V' or 'A'). inArray: the call it belongs
    // to is worked out as an array (Excel's forced-array evaluation) or as an ordinary formula.
    private static void Assign(Node node, char argumentClass, bool inArray, Dictionary<Ptg, byte> classes, Func<int, string?> nameAt)
    {
        switch (node.Token)
        {
            case AttrPtg: // SUM of one argument
                AssignArguments(null, node, inArray, classes, nameAt);
                return;
            case RangePtg or UnionPtg or IntersectionPtg:
                foreach (var operand in node.Arguments)
                    Assign(operand, 'R', inArray, classes, nameAt);
                return;
            case AbstractFunctionPtg function:
                var observed = ClassesOf(function, node, nameAt);
                var call = inArray ? observed.ArrayCall : observed.CellCall;
                // A function that returns a reference gives one only where a reference is taken:
                // under an operator, {=SUM(1+IF(...))}, it gives an array.
                if (call == 'R' && argumentClass != 'R')
                    call = inArray ? 'A' : 'V';
                classes[function] = call switch { 'R' => Ptg.CLASS_REF, 'V' => Ptg.CLASS_VALUE, _ => Ptg.CLASS_ARRAY };
                AssignArguments(function, node, inArray, classes, nameAt);
                return;
            case OperationPtg:
                // An operator's operands are values: arrays in an argument that takes an array, values
                // in one that takes a single value (VLOOKUP's lookup value), where a call under the
                // operator is still worked out as an array (OFFSET(B1,ROW(B1:B3)-1,0)).
                foreach (var operand in node.Arguments)
                {
                    if (operand.Token is OperandPtg or ArrayPtg)
                        Assign(operand, inArray && argumentClass != 'V' ? 'A' : 'V', inArray, classes, nameAt);
                    else
                        Assign(operand, inArray && argumentClass != 'V' ? 'A' : argumentClass, inArray, classes, nameAt);
                }
                return;
            default:
                if (!node.Token.IsBaseToken)
                    classes[node.Token] = argumentClass switch { 'R' => Ptg.CLASS_REF, 'V' => Ptg.CLASS_VALUE, _ => Ptg.CLASS_ARRAY };
                return;
        }
    }

    private static void AssignArguments(AbstractFunctionPtg? function, Node node, bool inArray, Dictionary<Ptg, byte> classes, Func<int, string?> nameAt)
    {
        if (function is null) // SUM of one argument, which takes a reference
        {
            AssignArgument(node.Arguments[0], 'R', inArray, classes, nameAt);
            return;
        }

        var observed = ClassesOf(function, node, nameAt);
        var arguments = inArray ? observed.ArrayArguments : observed.CellArguments;
        var first = function is FuncVarPtg { FunctionIndex: 255 } ? 1 : 0;
        if (first == 1)
            classes[node.Arguments[0].Token] = Ptg.CLASS_REF; // the function's name
        for (var argument = first; argument < node.Arguments.Count; argument++)
            AssignArgument(node.Arguments[argument], ArgumentClass(arguments, argument - first), inArray, classes, nameAt);
    }

    // A call given directly to an argument that takes a single value (INDEX(B1:B3,MATCH(...))) is
    // worked out as an ordinary formula; in an argument that takes a reference or an array, a call
    // in an array formula is worked out as an array, and one in an ordinary formula only where the
    // argument takes an array (SUMPRODUCT).
    private static void AssignArgument(Node argument, char argumentClass, bool inArray, Dictionary<Ptg, byte> classes, Func<int, string?> nameAt)
    {
        var argumentInArray = argument.Token is AbstractFunctionPtg
            ? argumentClass == 'A' || (inArray && argumentClass == 'R')
            : inArray;
        Assign(argument, argumentClass, argumentInArray, classes, nameAt);
    }

    private static (string ArrayArguments, char ArrayCall, string CellArguments, char CellCall) ClassesOf(
        AbstractFunctionPtg function, Node node, Func<int, string?> nameAt)
    {
        string? name;
        if (function is FuncVarPtg { FunctionIndex: 255 })
        {
            name = node.Arguments.Count > 0 && node.Arguments[0].Token is NamePtg called ? nameAt(called.Index) : null;
            if (name is not null)
                name = name.Replace("_xlfn._xlws.", "", StringComparison.OrdinalIgnoreCase).Replace("_xlfn.", "", StringComparison.OrdinalIgnoreCase);
        }
        else
        {
            name = function.Name;
        }

        if (name is not null && Observed.TryGetValue(name, out var observed))
            return observed;

        // A function Excel was not asked about (a user-defined function, or one newer than the
        // table): its own classes where NPOI has them, value arguments becoming arrays in an array.
        if (function is not FuncVarPtg { FunctionIndex: 255 } &&
            FunctionMetadataRegistry.GetFunctionByIndex(function.FunctionIndex) is { ParameterClassCodes: { } codes } metadata)
        {
            var cell = string.Concat(codes.Select(code => code switch { Ptg.CLASS_REF => 'R', Ptg.CLASS_VALUE => 'V', _ => 'A' }));
            var returnsReference = metadata.ReturnClassCode == Ptg.CLASS_REF;
            return (cell.Replace('V', 'A'), returnsReference ? 'R' : 'A', cell, returnsReference ? 'R' : 'V');
        }
        // A user-defined function: Excel passes it references and takes a reference back.
        return ("R", 'R', "R", 'R');
    }

    // Arguments past the ones Excel was asked about repeat the last one, or the last two when the
    // function takes them in pairs (SUMIFS's ranges and criteria).
    private static char ArgumentClass(string arguments, int index)
    {
        if (arguments.Length == 0)
            return 'A';
        if (index < arguments.Length)
            return arguments[index];
        var n = arguments.Length;
        var paired = n >= 4 && arguments[n - 1] == arguments[n - 3] && arguments[n - 2] == arguments[n - 4] &&
            arguments[n - 1] != arguments[n - 2];
        return paired ? arguments[n - 2 + (index - n) % 2] : arguments[n - 1];
    }
}
