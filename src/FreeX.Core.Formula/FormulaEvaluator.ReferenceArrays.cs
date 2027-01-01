using FreeX.Core.Model;

namespace FreeX.Core.Formula;

// OFFSET and INDIRECT given an array (=OFFSET(A1,{0;1;2},0), =INDIRECT({"S2";"S3"}&"!A1:A3"))
// give an array of references in Excel. A function that takes a reference there (N, T,
// SUBTOTAL, SUMIF, COUNTIF and the rest of the *IF(S) family, COUNTBLANK) is then called once for
// each reference, and the results form an array of the same shape:
//   SUMPRODUCT(SUBTOTAL(103,OFFSET(A2,ROW(A2:A9)-ROW(A2),0)))  counts the visible rows of a list;
//   SUMPRODUCT(SUMIF(INDIRECT("'"&Sheets&"'!A1:A9"),">0"))    totals a list of sheets.
// FreeX gave #VALUE! (OFFSET) or #REF! (INDIRECT) for these. Here such a call is rewritten once
// per item of the array, with OFFSET's or INDIRECT's value arguments replaced by that item, and
// each rewritten call is evaluated as usual. Arrays of different shapes are combined as Excel
// combines them: a row or column of one item stretches, and an item past the end of a shorter
// array is #N/A. Measured in Excel 365; OFFSET or INDIRECT with an array given to other functions
// (SUM, LEN, ...) is left as it was.
public sealed partial class FormulaEvaluator
{
    private bool TryEvaluateReferenceArrayArguments(string functionName, FunctionCallNode node, IEvalContext context, out ScalarValue result)
    {
        result = BlankValue.Instance;
        if (!TakesReferenceArray(functionName, 0) && !TakesReferenceArray(functionName, 1))
            return false;

        List<(int Position, FormulaNode?[,] Items)>? arrays = null;
        for (var position = 0; position < node.Arguments.Count; position++)
        {
            if (!TakesReferenceArray(functionName, position) ||
                node.Arguments[position] is not FunctionCallNode { FunctionName: var name } call ||
                !(name.Equals("OFFSET", StringComparison.OrdinalIgnoreCase) || name.Equals("INDIRECT", StringComparison.OrdinalIgnoreCase)))
                continue;
            if (ReferenceArrayItems(call, context) is { } items)
                (arrays ??= []).Add((position, items));
        }
        if (arrays is null)
            return false;

        // Call the function once for each item: an item that is an error is the result there.
        var rows = arrays.Max(array => array.Items.GetLength(0));
        var columns = arrays.Max(array => array.Items.GetLength(1));
        var calls = new ScalarValue[rows, columns];
        for (var row = 0; row < rows; row++)
        {
            for (var column = 0; column < columns; column++)
            {
                var arguments = node.Arguments.ToArray();
                ScalarValue? error = null;
                foreach (var (position, items) in arrays)
                {
                    var item = Broadcast(items, row, column, out var inRange);
                    if (!inRange)
                        error ??= ErrorValue.NA;
                    else if (item is ErrorNode { Error: var itemError })
                        error ??= itemError;
                    else
                        arguments[position] = item!;
                }
                calls[row, column] = error ?? EvaluateFunction(node with { Arguments = arguments }, context);
            }
        }

        // A call can itself give an array (an array of criteria, =SUMIF(INDIRECT(...),{">0",">5"})):
        // the results are combined with the array of references by the same rule.
        var outRows = rows;
        var outColumns = columns;
        foreach (var value in calls)
        {
            if (value is RangeValue array)
            {
                outRows = Math.Max(outRows, array.RowCount);
                outColumns = Math.Max(outColumns, array.ColCount);
            }
        }
        var cells = new ScalarValue[outRows, outColumns];
        for (var row = 0; row < outRows; row++)
        {
            for (var column = 0; column < outColumns; column++)
            {
                var value = Broadcast(calls, row, column, out var inRange);
                if (inRange && value is RangeValue array)
                    value = Broadcast(array.Cells, row, column, out inRange);
                cells[row, column] = inRange ? value ?? BlankValue.Instance : ErrorValue.NA;
            }
        }
        result = outRows == 1 && outColumns == 1 ? cells[0, 0] : new RangeValue(cells);
        return true;
    }

    // The argument positions that take a reference, where an array of references is called item
    // by item.
    private static bool TakesReferenceArray(string functionName, int position) =>
        functionName.ToUpperInvariant() switch
        {
            "N" or "T" or "COUNTBLANK" or "COUNTIF" => position == 0,
            "SUBTOTAL" => position >= 1,
            "SUMIF" or "AVERAGEIF" => position is 0 or 2,
            "SUMIFS" or "AVERAGEIFS" or "MAXIFS" or "MINIFS" => position == 0 || position % 2 == 1,
            "COUNTIFS" => position % 2 == 0,
            _ => false,
        };

    // An OFFSET or INDIRECT call for each item of the array given to it, with that item in place of
    // the array (an ErrorNode where the item is an error); null when none of its arguments is an
    // array. OFFSET's first argument stays as written: it is the reference the offsets start from.
    private FormulaNode?[,]? ReferenceArrayItems(FunctionCallNode call, IEvalContext context)
    {
        var first = call.FunctionName.Equals("OFFSET", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        var values = new ScalarValue?[call.Arguments.Count];
        var rows = 1;
        var columns = 1;
        var hasArray = false;
        for (var index = first; index < call.Arguments.Count; index++)
        {
            if (call.Arguments[index] is OmittedArgumentNode)
                continue;
            var value = EvaluateNode(call.Arguments[index], context);
            if (value is RangeValue { RowCount: 1, ColCount: 1 } single)
                value = single.Cells[0, 0];
            if (value is RangeValue array)
            {
                hasArray = true;
                rows = Math.Max(rows, array.RowCount);
                columns = Math.Max(columns, array.ColCount);
            }
            values[index] = value;
        }
        if (!hasArray)
            return null;

        var items = new FormulaNode?[rows, columns];
        for (var row = 0; row < rows; row++)
        {
            for (var column = 0; column < columns; column++)
            {
                var arguments = call.Arguments.ToArray();
                FormulaNode? error = null;
                for (var index = first; index < values.Length; index++)
                {
                    if (values[index] is not { } value)
                        continue;
                    if (value is RangeValue array)
                    {
                        value = Broadcast(array.Cells, row, column, out var inRange)!;
                        if (!inRange)
                            value = ErrorValue.NA;
                    }
                    switch (value)
                    {
                        case ErrorValue itemError:
                            error ??= new ErrorNode(itemError);
                            break;
                        case NumberValue number:
                            arguments[index] = new NumberNode(number.Value);
                            break;
                        case DateTimeValue date:
                            arguments[index] = new NumberNode(date.Value);
                            break;
                        case BoolValue logical:
                            arguments[index] = new BooleanNode(logical.Value);
                            break;
                        case TextValue text:
                            arguments[index] = new StringNode(text.Value);
                            break;
                        case BlankValue:
                            // An empty cell: what OFFSET and INDIRECT do with a blank argument.
                            arguments[index] = first == 1 ? new OmittedArgumentNode() : new StringNode("");
                            break;
                        default:
                            error ??= new ErrorNode(ErrorValue.Value);
                            break;
                    }
                }
                items[row, column] = error ?? call with { Arguments = arguments };
            }
        }
        return items;
    }

    // The item of an array for a cell of the combined array: a single row or column stretches, and
    // a cell past the end of a shorter array has none.
    private static T? Broadcast<T>(T?[,] items, int row, int column, out bool inRange)
    {
        var rows = items.GetLength(0);
        var columns = items.GetLength(1);
        var itemRow = rows == 1 ? 0 : row;
        var itemColumn = columns == 1 ? 0 : column;
        inRange = itemRow < rows && itemColumn < columns;
        return inRange ? items[itemRow, itemColumn] : default;
    }
}
