using FreeX.Core.Model;

namespace FreeX.Core.Formula;

public sealed partial class FormulaEvaluator
{
    // GROUPBY(row_fields, values, function, ...) / PIVOTBY(row_fields, col_fields, values, function, ...).
    // The function argument is resolved from the syntax tree, because Excel accepts there an eta-reduced
    // built-in (SUM, PERCENTOF), a LAMBDA, a HSTACK/VSTACK vector of them, and a vector paired with a label
    // vector (VSTACK(HSTACK(SUM,AVERAGE),{"Sum","Avg"})). The rest are ordinary array-aware arguments.
    private ScalarValue EvaluateGroupByFamily(FunctionCallNode node, IEvalContext context, int minArgs, int maxArgs)
    {
        if (node.Arguments.Count < minArgs || node.Arguments.Count > maxArgs)
            return ErrorValue.Value;

        bool isPivot = node.FunctionName == "PIVOTBY";
        int functionIndex = isPivot ? 3 : 2;

        var spec = ResolveGroupAggregationSpec(node.Arguments[functionIndex], context, out var specError);
        if (spec is null) return specError ?? ErrorValue.Value;

        var args = new ScalarValue?[node.Arguments.Count];
        for (int i = 0; i < node.Arguments.Count; i++)
        {
            if (i == functionIndex) continue;
            var argNode = node.Arguments[i];
            if (argNode is OmittedArgumentNode) continue;
            var value = EvaluateArrayOperand(argNode, context);
            if (value is UnionValue union) value = MaterializeUnionRangeValue(union);
            args[i] = value;
        }

        return isPivot
            ? BuiltInFunctions.PivotByFunction(args, spec, context)
            : BuiltInFunctions.GroupByFunction(args, spec, context);
    }

    private GroupAggregationSpec? ResolveGroupAggregationSpec(FormulaNode node, IEvalContext context, out ErrorValue? error)
    {
        error = null;

        if (node is FunctionCallNode { FunctionName: "HSTACK" or "VSTACK" } stack && stack.Arguments.Count > 0)
        {
            bool vertical = stack.FunctionName == "VSTACK";

            // VSTACK(HSTACK(f1,f2), labels) / HSTACK(VSTACK(f1,f2), labels): a function vector with its labels.
            if (stack.Arguments.Count == 2 &&
                stack.Arguments[0] is FunctionCallNode { FunctionName: "HSTACK" or "VSTACK" } inner &&
                inner.FunctionName != stack.FunctionName)
            {
                var functions = ResolveGroupAggregationSpec(inner, context, out error);
                if (functions is null) return null;
                var labels = EvaluateArrayOperand(stack.Arguments[1], context);
                if (labels is ErrorValue labelError) { error = labelError; return null; }
                var labelCells = labels is RangeValue labelRange ? labelRange.Flatten() : [labels];
                if (labelCells.Count != functions.Functions.Count) { error = ErrorValue.Value; return null; }
                var relabeled = new List<GroupAggregation>(labelCells.Count);
                for (int i = 0; i < labelCells.Count; i++)
                {
                    if (labelCells[i] is ErrorValue cellError) { error = cellError; return null; }
                    relabeled.Add(functions.Functions[i] with { Label = LabelText(labelCells[i]) });
                }
                return new GroupAggregationSpec(relabeled, functions.Vertical);
            }

            var items = new List<GroupAggregation>(stack.Arguments.Count);
            foreach (var argument in stack.Arguments)
            {
                var single = ResolveGroupAggregation(argument, context, out error);
                if (single is null) return null;
                items.Add(single);
            }
            return new GroupAggregationSpec(items, vertical);
        }

        var aggregation = ResolveGroupAggregation(node, context, out error);
        return aggregation is null ? null : new GroupAggregationSpec([aggregation], false);
    }

    private GroupAggregation? ResolveGroupAggregation(FormulaNode node, IEvalContext context, out ErrorValue? error)
    {
        error = null;

        // Eta-reduced built-in: SUM behaves as LAMBDA(x,SUM(x)); a function that needs two arguments
        // (PERCENTOF) as LAMBDA(subset,total,PERCENTOF(subset,total)).
        if (node is NamedRangeNode { SheetQualifier: null } named &&
            context.TryResolveLambdaBinding(named.Name) is null)
        {
            var upper = named.Name.ToUpperInvariant();
            if (upper.StartsWith("_XLETA.", StringComparison.Ordinal)) upper = upper["_XLETA.".Length..];
            if (BuiltInFunctions.TryGet(upper, out var entry))
            {
                int parameterCount = entry.MinArgs >= 2 ? 2 : 1;
                var parameters = new List<string>(parameterCount);
                var callArgs = new List<FormulaNode>(parameterCount);
                for (int p = 1; p <= parameterCount; p++)
                {
                    parameters.Add("_p" + p);
                    callArgs.Add(new NamedRangeNode("_p" + p));
                }
                var lambda = new LambdaValue(parameters, new FunctionCallNode(upper, callArgs), context);
                return new GroupAggregation(lambda, upper);
            }
        }

        var value = EvaluateArrayOperand(node, context);
        switch (value)
        {
            case LambdaValue lambda when lambda.Parameters.Count is 1 or 2:
                return new GroupAggregation(lambda, node is NamedRangeNode bound ? bound.Name : "LAMBDA");
            case ErrorValue e:
                error = e;
                return null;
            default:
                error = ErrorValue.Value;
                return null;
        }
    }

    private static string LabelText(ScalarValue value) => value switch
    {
        TextValue t => t.Value,
        NumberValue n => n.Value.ToString(System.Globalization.CultureInfo.InvariantCulture),
        BoolValue b => b.Value ? "TRUE" : "FALSE",
        _ => "",
    };
}
