using System.Text;

namespace FreeX.Core.Formula;

/// <summary>
/// Shows a legacy formula (one read from a file as a plain, non-array formula, so Excel evaluates
/// it with implicit intersection) the way Excel shows it: with an <c>@</c> before each operand that
/// implicit intersection reduces to one value, as in <c>=@UNIQUE(A1:A3)</c>, <c>=LEN(@A1:A3)</c> or
/// <c>=@A1:A3+1</c>. Without it, editing the formula and entering it again would make it a
/// dynamic-array formula that spills or computes differently.
///
/// The rules follow what Excel shows for each operand, checked formula by formula in Excel:
/// <list type="bullet">
/// <item>A range, an intersection of ranges, a defined name that refers to more than one cell, or a
/// function that can return more than one value gets an <c>@</c> where a single value is expected:
/// the whole formula, an operator's operand, or a value (V) parameter of a built-in function
/// (<c>=VLOOKUP(@A1:A3,B:C,2,0)</c>, <c>=COUNTIF(B:B,@A:A)</c>, <c>=ISNUMBER(@A1:A3)</c>).</item>
/// <item>Reference (R) and array (A) parameters take their argument whole: <c>=SUM(A1:A3)</c>,
/// <c>=MATCH(@A1:A3,B:B,0)</c>, <c>=SUMPRODUCT(A1:A3*B1:B3)</c>; an expression inside a reference
/// parameter still reduces its operands (<c>=SUM(@A1:A3*2)</c>), and nothing inside an array
/// parameter does.</item>
/// <item>An array constant gets an <c>@</c> only outside any reference or array parameter, and outside
/// the arguments of an array function such as TRANSPOSE:
/// <c>=SUMIF(A:A,@{"x","y"},B:B)</c> but <c>=SUM(SUMIF(A:A,{"x","y"},B:B))</c>.</item>
/// <item>Functions that can return more than one value: INDEX unless its row and column are
/// positive numbers or MATCH results (<c>=INDEX(A:A,MATCH(D1,B:B,0))</c> has none, and
/// <c>=@INDEX(A:A,ROW())</c> has one), OFFSET unless its height and width are 1 (given, or taken
/// from a single-cell base), INDIRECT, CELL, ROW and COLUMN of a range, IF and CHOOSE when a result
/// they choose from is one of these, the built-in array functions (TRANSPOSE, MMULT, LINEST, ...),
/// and the newer functions that return arrays (UNIQUE, FILTER, SEQUENCE, SORT, ...).</item>
/// </list>
/// Where Excel's choice depends on more than this (XLOOKUP's result column, LET, the parameters of
/// newer functions, user-defined functions, table references), no <c>@</c> is shown: the formula
/// is shown as it was written.
/// </summary>
public static class ImplicitIntersectionDisplay
{
    private enum Context { Value, Reference, Array }

    // Newer functions (not in the BIFF function table) that Excel shows with an @ in a legacy formula.
    private static readonly HashSet<string> ArrayFunctions = new(StringComparer.OrdinalIgnoreCase)
    {
        "UNIQUE", "SORT", "SORTBY", "FILTER", "SEQUENCE", "RANDARRAY", "TEXTSPLIT", "VSTACK", "HSTACK",
        "TAKE", "DROP", "CHOOSEROWS", "CHOOSECOLS", "EXPAND", "TOCOL", "TOROW", "WRAPROWS", "WRAPCOLS",
        "MODE.MULT", "BYROW", "BYCOL", "MAP", "SCAN", "MAKEARRAY", "IFS", "SWITCH",
    };

    /// <summary>
    /// Returns <paramref name="formulaText"/> (without its leading '=') with Excel's implicit-intersection
    /// <c>@</c>s inserted, keeping the rest of the text as written. <paramref name="isMultiCellName"/> tells
    /// whether a defined name refers to more than one cell; names are left alone without it.
    /// </summary>
    public static string Insert(string formulaText, Func<NamedRangeNode, bool>? isMultiCellName = null)
    {
        ArgumentNullException.ThrowIfNull(formulaText);

        FormulaNode root;
        IReadOnlyDictionary<FormulaNode, int> starts;
        try
        {
            root = Parser.ParseRecordingOperandStarts(formulaText, out starts);
        }
        catch (FormulaParseException)
        {
            return formulaText;
        }

        var walker = new Walker(isMultiCellName ?? (static _ => false), starts);
        walker.Visit(root, Context.Value, outsideReferenceParameter: true);
        if (walker.Positions.Count == 0)
            return formulaText;

        var text = new StringBuilder(formulaText);
        foreach (var position in walker.Positions.OrderByDescending(position => position))
            text.Insert(position, '@');
        return text.ToString();
    }

    private sealed class Walker(Func<NamedRangeNode, bool> isMultiCellName, IReadOnlyDictionary<FormulaNode, int> starts)
    {
        public HashSet<int> Positions { get; } = [];

        public void Visit(FormulaNode node, Context context, bool outsideReferenceParameter)
        {
            switch (node)
            {
                case UnaryOpNode { Operator: UnaryOperator.ImplicitIntersection } explicitIntersection:
                    Visit(explicitIntersection.Operand, Context.Reference, outsideReferenceParameter: false);
                    return;

                case UnaryOpNode unary:
                    Visit(unary.Operand, OperandContext(context), outsideReferenceParameter);
                    return;

                case BinaryOpNode binary:
                    Visit(binary.Left, OperandContext(context), outsideReferenceParameter);
                    Visit(binary.Right, OperandContext(context), outsideReferenceParameter);
                    return;

                case ArrayConstantNode:
                    if (context == Context.Value && outsideReferenceParameter)
                        Mark(node);
                    return;

                case FunctionCallNode call:
                    VisitCall(call, context, outsideReferenceParameter);
                    return;

                default:
                    if (context == Context.Value && IsMultiCellReference(node))
                        Mark(node);
                    return;
            }
        }

        private static Context OperandContext(Context context) =>
            context == Context.Array ? Context.Array : Context.Value;

        private void VisitCall(FunctionCallNode call, Context context, bool outsideReferenceParameter)
        {
            if (context == Context.Array)
            {
                foreach (var argument in call.Arguments)
                    Visit(argument, Context.Array, outsideReferenceParameter: false);
                return;
            }

            if (!ExcelFunctionTable.TryGetByName(call.FunctionName, out var info))
            {
                // A newer or user-defined function: its arguments are shown as written, and only the
                // known array functions are reduced.
                if (context == Context.Value && ArrayFunctions.Contains(call.FunctionName))
                    Mark(call);
                foreach (var argument in call.Arguments)
                    Visit(argument, Context.Reference, outsideReferenceParameter: false);
                return;
            }

            // IF and CHOOSE hand back the result they choose; when one of those can be more than one
            // value, Excel reduces the whole call (=@IF(A1>0,A1:A3,0)) and shows the results as written.
            if (call.FunctionName is "IF" or "CHOOSE" && context == Context.Value &&
                call.Arguments.Skip(1).Any(IsMultiValued))
            {
                Mark(call);
                Visit(call.Arguments[0], Context.Value, outsideReferenceParameter);
                foreach (var argument in call.Arguments.Skip(1))
                    Visit(argument, Context.Reference, outsideReferenceParameter: false);
                return;
            }

            if (context == Context.Value && IsMultiValued(call))
                Mark(call);

            for (var i = 0; i < call.Arguments.Count; i++)
            {
                var argument = call.Arguments[i];
                var argumentContext = info.ParameterClass(i) switch
                {
                    'A' => Context.Array,
                    // An array function evaluates a reference argument as an array: =@LINEST(A1:A3*2,B1:B3).
                    'R' => info.ReturnClass == 'A' ? Context.Array : Context.Reference,
                    _ => Context.Value,
                };
                // INDEX evaluates a first argument that is not a reference as an array:
                // =MAX(INDEX((B2:B11=F2)*A2:A11,0)).
                if (i == 0 && call.FunctionName == "INDEX" && !IsReferenceShaped(argument))
                    argumentContext = Context.Array;
                // An array function takes an array constant whole: =@TRANSPOSE({1,2}).
                Visit(argument, argumentContext,
                    outsideReferenceParameter && argumentContext == Context.Value && info.ReturnClass != 'A');
            }
        }

        private bool IsMultiValued(FormulaNode node) => node switch
        {
            ArrayConstantNode => true,
            FunctionCallNode call => CallIsMultiValued(call),
            _ => IsMultiCellReference(node),
        };

        private bool CallIsMultiValued(FunctionCallNode call)
        {
            if (!ExcelFunctionTable.TryGetByName(call.FunctionName, out var info))
                return ArrayFunctions.Contains(call.FunctionName);

            var arguments = call.Arguments;
            switch (call.FunctionName)
            {
                case "INDEX":
                    // A row or column that is not a positive number or a MATCH result can be 0, which
                    // returns the whole column or row; INDEX of an array constant returns an array.
                    return arguments.Count > 0 && !IsReferenceShaped(arguments[0]) ||
                        arguments.Skip(1).Take(2).Any(argument => !IsPositiveNumber(argument) &&
                            argument is not FunctionCallNode { FunctionName: "MATCH" });
                case "OFFSET":
                {
                    var height = arguments.Count > 3 ? arguments[3] : null;
                    var width = arguments.Count > 4 ? arguments[4] : null;
                    bool IsOne(FormulaNode? size) => size is NumberNode { Value: 1 };
                    if (IsOne(height) && IsOne(width))
                        return false;
                    var singleCellBase = arguments.Count > 0 && (arguments[0] is CellRefNode ||
                        arguments[0] is NamedRangeNode name && !isMultiCellName(name));
                    return !singleCellBase ||
                        height is not (null or OmittedArgumentNode) && !IsOne(height) ||
                        width is not (null or OmittedArgumentNode) && !IsOne(width);
                }
                case "INDIRECT" or "CELL":
                    return true;
                case "ROW" or "COLUMN":
                    return arguments.Count > 0 && IsMultiCellReference(arguments[0]);
                case "IF":
                    return arguments.Skip(1).Any(IsMultiValued);
                case "CHOOSE":
                    return arguments.Skip(1).Any(IsMultiValued);
                case "RTD":
                    return false;
                default:
                    return info.ReturnClass == 'A';
            }
        }

        private bool IsMultiCellReference(FormulaNode node) => node switch
        {
            RangeRefNode range => range.EndSheetName is null,
            FullColumnRangeRefNode or FullRowRangeRefNode => true,
            IntersectionNode => true,
            NamedRangeNode name => isMultiCellName(name),
            _ => false,
        };

        private static bool IsReferenceShaped(FormulaNode node) => node is CellRefNode or RangeRefNode
            or FullColumnRangeRefNode or FullRowRangeRefNode or NamedRangeNode or StructuredReferenceNode
            or StructuredCurrentRowReferenceNode or IntersectionNode or NamedRangeEndpointNode or UnionNode
            or FunctionCallNode { FunctionName: "OFFSET" or "INDIRECT" or "INDEX" or "CHOOSE" or "IF" };

        private static bool IsPositiveNumber(FormulaNode node) => node is NumberNode { Value: >= 1 };

        private void Mark(FormulaNode node)
        {
            if (starts.TryGetValue(node, out var start))
                Positions.Add(start);
        }
    }
}
