using System.Runtime.CompilerServices;

namespace FreeX.Core.Formula;

/// <summary>
/// Gives a legacy (non-array, <c>FormulaArrayMode.Implicit</c>) formula Excel's pre-dynamic-array
/// meaning by inserting the implicit-intersection operator (<c>@</c>) where Excel applies it.
/// Modern Excel does the same when it opens such a formula: it shows the <c>@</c> it inserts.
///
/// Excel decides per operand from the class of the parameter it is passed to (the R/V/A classes in
/// <see cref="ExcelFunctionTable"/>):
/// <list type="bullet">
/// <item>A reference passed to a value (V) parameter, or used as an operator operand or as the whole
/// formula, is intersected with the formula cell's row or column: <c>=LEN(A1:A9)</c> in row 3 reads
/// A3, and <c>=COUNTIF(B:B,A:A)</c> uses the criterion in the formula's own row.</item>
/// <item>Reference (R) parameters keep the whole reference (<c>SUM</c>, <c>COUNTIF</c>'s range,
/// <c>VLOOKUP</c>'s table, <c>ROW</c>), and array (A) parameters evaluate their whole argument as an
/// array (<c>SUMPRODUCT</c>, <c>MMULT</c>), including the operands of any expression inside.</item>
/// <item>A function result used as a value is reduced the same way: a reference result
/// (<c>INDEX</c>, <c>OFFSET</c>) is intersected, and an array result shows its first element, so
/// <c>=ROW(A5:A9)</c> is 5 and <c>=COLUMN(C1:E1)</c> is 3 wherever the formula sits.</item>
/// </list>
/// Array constants are not intersected: Excel evaluates <c>{...}</c> as an array even in a legacy
/// formula, so <c>=SUM(SUMIF(A:A,{"x","y"},B:B))</c> adds both criteria (a lone <c>=SUMIF(...)</c>
/// shows the first element).
/// Functions missing from the table (newer than the BIFF function list, or user-defined) keep their
/// arguments as written; their result still gets the outer reduction.
/// </summary>
public static class LegacyImplicitIntersectionRewriter
{
    private enum Context { Value, Reference, Array }

    private static readonly ConditionalWeakTable<FormulaNode, FormulaNode> Cache = new();

    /// <summary>Returns the legacy-semantics form of <paramref name="formula"/>; the result is cached per parsed AST.</summary>
    public static FormulaNode Rewrite(FormulaNode formula)
    {
        ArgumentNullException.ThrowIfNull(formula);
        return Cache.GetValue(formula, static f => Rewrite(f, Context.Value));
    }

    private static FormulaNode Rewrite(FormulaNode node, Context context)
    {
        switch (node)
        {
            case RangeRefNode or FullColumnRangeRefNode or FullRowRangeRefNode or NamedRangeNode
                or StructuredReferenceNode or IntersectionNode or NamedRangeEndpointNode or UnionNode:
                return context == Context.Value ? Intersect(node) : node;

            case UnaryOpNode { Operator: UnaryOperator.ImplicitIntersection }:
                return node;

            case UnaryOpNode unary:
            {
                var operand = Rewrite(unary.Operand, OperandContext(context));
                return ReferenceEquals(operand, unary.Operand) ? node : unary with { Operand = operand };
            }

            case BinaryOpNode binary:
            {
                var operandContext = OperandContext(context);
                var left = Rewrite(binary.Left, operandContext);
                var right = Rewrite(binary.Right, operandContext);
                return ReferenceEquals(left, binary.Left) && ReferenceEquals(right, binary.Right)
                    ? node
                    : binary with { Left = left, Right = right };
            }

            case FunctionCallNode call:
                return RewriteCall(call, context);

            default:
                return node;
        }
    }

    // Operators produce values: their operands are intersected unless the whole expression is
    // being evaluated as an array.
    private static Context OperandContext(Context context) =>
        context == Context.Array ? Context.Array : Context.Value;

    private static FormulaNode RewriteCall(FunctionCallNode call, Context context)
    {
        if (call.FunctionName == "ANCHORARRAY")
            return context == Context.Value ? Intersect(call) : call;

        if (!ExcelFunctionTable.TryGetByName(call.FunctionName, out var info))
            return context == Context.Value ? Intersect(call) : call;

        // IF and CHOOSE hand one of their reference arguments straight back; used as a value, the
        // chosen reference is intersected like a bare reference would be.
        bool passesReferenceThrough = call.FunctionName is "IF" or "CHOOSE";

        FormulaNode[]? rewritten = null;
        for (int i = 0; i < call.Arguments.Count; i++)
        {
            var argument = call.Arguments[i];
            var argumentContext = ArgumentContext(info, i, context, passesReferenceThrough);
            // INDEX's first argument takes an array when it is not a reference: the well-known
            // non-CSE =MAX(INDEX((B2:B11=F2)*A2:A11,0)) and =INDEX(A+B,1,2) evaluate the whole
            // expression in legacy Excel instead of intersecting its operands.
            if (i == 0 && call.FunctionName == "INDEX" && argumentContext == Context.Reference && !IsReferenceShaped(argument))
                argumentContext = Context.Array;
            var newArgument = Rewrite(argument, argumentContext);
            if (!ReferenceEquals(newArgument, argument))
            {
                rewritten ??= [.. call.Arguments];
                rewritten[i] = newArgument;
            }
        }

        FormulaNode result = rewritten is null ? call : call with { Arguments = rewritten };
        // A value-class function whose parameters are all values returns one value already.
        bool mayReturnRange = info.ReturnClass != 'V' || info.ParameterClasses.Contains('R') || info.ParameterClasses.Contains('A');
        return context == Context.Value && mayReturnRange && !passesReferenceThrough ? Intersect(result) : result;
    }

    private static Context ArgumentContext(ExcelFunctionInfo info, int index, Context context, bool passesReferenceThrough)
    {
        if (context == Context.Array)
            return Context.Array;

        // An array function (TRANSPOSE, LINEST, FREQUENCY, ...) evaluates its reference and array
        // arguments as arrays, but still intersects a value argument: a plain =TRANSPOSE(A1:A3)
        // in row 2 shows A2, as Excel's =@TRANSPOSE(@A1:A3) says.
        if (info.ReturnClass == 'A')
            return info.ParameterClass(index) == 'V' ? Context.Value : Context.Array;

        return info.ParameterClass(index) switch
        {
            'A' => Context.Array,
            'R' when passesReferenceThrough && context == Context.Value => Context.Value,
            'R' => Context.Reference,
            _ => Context.Value,
        };
    }

    private static bool IsReferenceShaped(FormulaNode node) => node is CellRefNode or RangeRefNode
        or FullColumnRangeRefNode or FullRowRangeRefNode or NamedRangeNode or StructuredReferenceNode
        or StructuredCurrentRowReferenceNode or IntersectionNode or NamedRangeEndpointNode or UnionNode
        or FunctionCallNode { FunctionName: "OFFSET" or "INDIRECT" or "INDEX" or "CHOOSE" or "IF" or "ANCHORARRAY" };

    private static UnaryOpNode Intersect(FormulaNode node) => new(UnaryOperator.ImplicitIntersection, node);
}
