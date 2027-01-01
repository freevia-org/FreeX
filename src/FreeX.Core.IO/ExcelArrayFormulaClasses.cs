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

    /// <summary>One token of a formula, with the tokens of its operands, in any file format.</summary>
    internal sealed class Node
    {
        public required NodeKind Kind { get; init; }

        /// <summary>A function's name, without its storage prefix; null when it is not known.</summary>
        public string? FunctionName { get; init; }

        /// <summary>A built-in function's index (the same in .xls and .xlsb), or -1.</summary>
        public int FunctionIndex { get; init; } = -1;

        /// <summary>A call by name (index 255): the first operand is the function's name.</summary>
        public bool IsNamedCall { get; init; }

        /// <summary>The name a name token refers to, for the function a call by name calls.</summary>
        public string? Name { get; init; }

        /// <summary>Sets the token's class ('R', 'V' or 'A'); null for a token without one.</summary>
        public Action<char>? SetClass { get; set; }

        public List<Node> Arguments { get; } = [];
    }

    internal enum NodeKind
    {
        /// <summary>A reference, name, constant or array constant.</summary>
        Operand,
        Function,
        /// <summary>SUM of one argument, written as an attribute token.</summary>
        AttrSum,
        Operator,
        /// <summary>The range, union and intersection operators.</summary>
        ReferenceOperator,
    }

    /// <summary>Sets the classes of an array formula's tokens in place; false when the formula has
    /// a token the rules do not cover, and nothing was changed.</summary>
    public static bool Apply(Ptg[] tokens, Func<int, string?> nameAt)
    {
        if (Parse(tokens, nameAt) is not { } root)
            return ExcelArrayConstantJumps.Fix(tokens);
        AssignArrayFormula(root);
        ExcelArrayConstantJumps.Fix(tokens);
        return true;
    }

    /// <summary>Sets the classes of an array formula, from its token tree.</summary>
    internal static void AssignArrayFormula(Node root) => AssignRoot(root);

    /// <summary>Sets the classes of an ordinary formula, from its token tree.</summary>
    internal static void AssignCellFormula(Node root) => Assign(root, 'V', inArray: false);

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

    /// <summary>Replaces the tokens of the array formula at <paramref name="anchor"/>; true when they changed.</summary>
    public static bool Replace(HSSFCell? anchor, Func<Ptg[], Ptg[]> replace)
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
        var replaced = replace(tokens);
        if (ReferenceEquals(replaced, tokens))
            return false;
        ArrayFormulaField.SetValue(array, NPOI.SS.Formula.Formula.Create(replaced));
        return true;
    }

    private static byte PtgClass(char cls) => cls switch { 'R' => Ptg.CLASS_REF, 'V' => Ptg.CLASS_VALUE, _ => Ptg.CLASS_ARRAY };

    private static Node? Parse(Ptg[] tokens, Func<int, string?> nameAt)
    {
        var stack = new Stack<Node>();
        foreach (var token in tokens)
        {
            switch (token)
            {
                case MemAreaPtg or MemErrPtg or MemFuncPtg or ExpPtg or TblPtg:
                    return null;
                case AttrPtg { IsSum: true }:
                    if (stack.Count == 0)
                        return null;
                    var summed = new Node { Kind = NodeKind.AttrSum };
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
                    var arguments = new Node[count];
                    for (var argument = count - 1; argument >= 0; argument--)
                        arguments[argument] = stack.Pop();
                    var node = operation switch
                    {
                        AbstractFunctionPtg function => FunctionNode(function, arguments, nameAt),
                        RangePtg or UnionPtg or IntersectionPtg => new Node { Kind = NodeKind.ReferenceOperator },
                        _ => new Node { Kind = NodeKind.Operator },
                    };
                    node.Arguments.AddRange(arguments);
                    stack.Push(node);
                    break;
                case OperandPtg or ScalarConstantPtg or ArrayPtg:
                    stack.Push(new Node
                    {
                        Kind = NodeKind.Operand,
                        // An array constant is array class wherever it is, as Excel writes it: in
                        // reference class, as an argument of IF, Excel refuses the file.
                        SetClass = token.IsBaseToken ? null
                            : token is ArrayPtg ? _ => token.PtgClass = Ptg.CLASS_ARRAY
                            : cls => token.PtgClass = PtgClass(cls),
                        Name = token is NamePtg named ? nameAt(named.Index) : null,
                    });
                    break;
                default:
                    return null;
            }
        }
        return stack.Count == 1 ? stack.Pop() : null;
    }

    private static Node FunctionNode(AbstractFunctionPtg function, Node[] arguments, Func<int, string?> nameAt)
    {
        var namedCall = function is FuncVarPtg { FunctionIndex: 255 };
        string? name;
        if (namedCall)
        {
            name = arguments.Length > 0 ? arguments[0].Name : null;
        }
        else
        {
            name = function.Name;
        }

        return new Node
        {
            Kind = NodeKind.Function,
            FunctionName = name is null ? null : StripStoragePrefix(name),
            FunctionIndex = namedCall ? -1 : function.FunctionIndex,
            IsNamedCall = namedCall,
            SetClass = cls => function.PtgClass = PtgClass(cls),
        };
    }

    /// <summary>NPOI's record of a built-in function, or null for an index it does not know.</summary>
    internal static FunctionMetadata? FunctionMetadata(int index)
    {
        try
        {
            return index is >= 0 and < 255 || index > 255 ? FunctionMetadataRegistry.GetFunctionByIndex(index) : null;
        }
        catch (IndexOutOfRangeException)
        {
            return null; // newer than NPOI's table
        }
    }

    internal static string StripStoragePrefix(string name) =>
        name.Replace("_xlfn._xlws.", "", StringComparison.OrdinalIgnoreCase).Replace("_xlfn.", "", StringComparison.OrdinalIgnoreCase);

    // The formula itself: a call is value class with its arguments worked out as in an array; the
    // operands of an operator at the top are values ({=B1:B3*2} keeps B1:B3 a value), and a call
    // under such an operator is worked out as the formula itself would be ({=1+SUM(IFERROR(...))}).
    private static void AssignRoot(Node node)
    {
        switch (node.Kind)
        {
            case NodeKind.Function:
                node.SetClass?.Invoke('V');
                AssignArguments(node, inArray: true, atRoot: true);
                return;
            case NodeKind.AttrSum:
                AssignArguments(node, inArray: true);
                return;
            case NodeKind.Operator:
                foreach (var operand in node.Arguments)
                    AssignRoot(operand);
                return;
            default:
                Assign(node, 'V', inArray: false);
                return;
        }
    }

    // A node in an argument of class argumentClass ('R', 'V' or 'A'). inArray: the call it belongs
    // to is worked out as an array (Excel's forced-array evaluation) or as an ordinary formula.
    private static void Assign(Node node, char argumentClass, bool inArray)
    {
        switch (node.Kind)
        {
            case NodeKind.AttrSum: // SUM of one argument
                AssignArguments(node, inArray);
                return;
            case NodeKind.ReferenceOperator:
                node.SetClass?.Invoke(argumentClass); // the token that wraps it, where there is one
                foreach (var operand in node.Arguments)
                    Assign(operand, 'R', inArray);
                return;
            case NodeKind.Function:
                var observed = ClassesOf(node);
                var call = inArray ? observed.ArrayCall : observed.CellCall;
                // A function that returns a reference gives one only where a reference is taken:
                // under an operator, {=SUM(1+IF(...))}, it gives an array.
                if (call == 'R' && argumentClass != 'R')
                    call = inArray ? 'A' : 'V';
                node.SetClass?.Invoke(call);
                AssignArguments(node, inArray);
                return;
            case NodeKind.Operator:
                // An operator's operands are values: arrays in an argument that takes an array, values
                // in one that takes a single value (VLOOKUP's lookup value), where a call under the
                // operator is still worked out as an array (OFFSET(B1,ROW(B1:B3)-1,0)).
                foreach (var operand in node.Arguments)
                {
                    if (operand.Kind == NodeKind.Operand)
                        Assign(operand, inArray && argumentClass != 'V' ? 'A' : 'V', inArray);
                    else
                        Assign(operand, inArray && argumentClass != 'V' ? 'A' : argumentClass, inArray);
                }
                return;
            default:
                node.SetClass?.Invoke(argumentClass);
                return;
        }
    }

    // atRoot: the call is the whole formula (or an operand of an operator that is). A range given
    // straight to one of its value arguments stays a value, as Excel writes {=LEN(B1:B3)} and
    // {=ISNUMBER(B1:B3)} over the cells they fill: each cell takes its own row of the range. As an
    // array the IS functions give #VALUE! in Excel.
    private static void AssignArguments(Node node, bool inArray, bool atRoot = false)
    {
        if (node.Kind == NodeKind.AttrSum) // SUM of one argument, which takes a reference
        {
            AssignArgument(node.Arguments[0], 'R', inArray);
            return;
        }

        var observed = ClassesOf(node);
        var arguments = inArray ? observed.ArrayArguments : observed.CellArguments;
        var first = node.IsNamedCall ? 1 : 0;
        if (first == 1 && node.Arguments.Count > 0)
            node.Arguments[0].SetClass?.Invoke('R'); // the function's name
        for (var argument = first; argument < node.Arguments.Count; argument++)
        {
            if (atRoot && node.Arguments[argument].Kind == NodeKind.Operand &&
                ArgumentClass(observed.CellArguments, argument - first) == 'V')
            {
                Assign(node.Arguments[argument], 'V', inArray);
                continue;
            }

            AssignArgument(node.Arguments[argument], ArgumentClass(arguments, argument - first), inArray);
        }
    }

    // A call given directly to an argument that takes a single value (INDEX(B1:B3,MATCH(...))) is
    // worked out as an ordinary formula; in an argument that takes a reference or an array, a call
    // in an array formula is worked out as an array, and one in an ordinary formula only where the
    // argument takes an array (SUMPRODUCT).
    private static void AssignArgument(Node argument, char argumentClass, bool inArray)
    {
        var argumentInArray = argument.Kind == NodeKind.Function
            ? argumentClass == 'A' || (inArray && argumentClass == 'R')
            : inArray;
        Assign(argument, argumentClass, argumentInArray);
    }

    private static (string ArrayArguments, char ArrayCall, string CellArguments, char CellCall) ClassesOf(Node node)
    {
        if (node.FunctionName is { } name && Observed.TryGetValue(name, out var observed))
            return observed;

        // A function Excel was not asked about (a user-defined function, or one newer than the
        // table): its own classes where NPOI has them, value arguments becoming arrays in an array.
        if (!node.IsNamedCall && node.FunctionIndex >= 0 &&
            FunctionMetadata(node.FunctionIndex) is { ParameterClassCodes: { } codes } metadata)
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
