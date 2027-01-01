using FreeX.Core.Model;

namespace FreeX.Core.Formula;

public sealed partial class FormulaEvaluator
{
    /// <summary>
    /// The one cell a reference-returning call selects, when it selects exactly one: OFFSET,
    /// INDIRECT, INDEX, CHOOSE, or IF choosing between such references. The *IF(S) family takes a
    /// reference in its range arguments, and Excel accepts a single cell from any of these there
    /// (=SUMIF(OFFSET(A1,2,0),"&gt;25") is A3's value when it matches), where FreeX gave #VALUE!.
    /// A range of several cells already arrives as a reference; null leaves every other shape,
    /// and any error, to the usual path.
    /// </summary>
    private CellRefNode? TryResolveSingleCellReference(FunctionCallNode node, IEvalContext context, int depth)
    {
        if (depth > 16)
            return null;

        if (node.FunctionName == "IF")
        {
            if (node.Arguments.Count is < 2 or > 3)
                return null;
            var condition = EvaluateNode(node.Arguments[0], context);
            if (condition is RangeValue { RowCount: 1, ColCount: 1 } single)
                condition = single.Cells[0, 0];
            bool chosen;
            switch (condition)
            {
                case BoolValue boolean:
                    chosen = boolean.Value;
                    break;
                case NumberValue number:
                    chosen = number.Value != 0;
                    break;
                default:
                    return null;
            }
            var branch = chosen ? node.Arguments[1] : node.Arguments.Count > 2 ? node.Arguments[2] : null;
            return branch switch
            {
                CellRefNode cell => cell,
                FunctionCallNode call => TryResolveSingleCellReference(call, context, depth + 1),
                _ => null,
            };
        }

        if (node.FunctionName is not ("OFFSET" or "INDIRECT" or "INDEX" or "CHOOSE"))
            return null;
        if (EvaluateReferenceReturningFunction(node, context) is not RangeValue { IsSheetReference: true, RowCount: 1, ColCount: 1 } reference)
            return null;
        return new CellRefNode(CellAddress.NumberToColumnName(reference.StartCol), reference.StartRow,
            SheetName: reference.SheetName);
    }
}
