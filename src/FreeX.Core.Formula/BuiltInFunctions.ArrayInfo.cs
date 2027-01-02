using FreeX.Core.Model;

namespace FreeX.Core.Formula;

public static partial class BuiltInFunctions
{
    // Array and information functions: TRANSPOSE, TYPE, ERROR.TYPE.

    private static ScalarValue Transpose(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args[0] is ErrorValue err) return err;
        if (args[0] is not RangeValue rv) return args[0]; // scalar passes through
        int rows = rv.RowCount;
        int cols = rv.ColCount;
        var result = new ScalarValue[cols, rows];
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++)
                result[c, r] = rv.Cells[r, c];
        // A whole column turns into a whole row, with the cells past the held ones as they were.
        return new RangeValue(result)
        {
            ReferenceRowCount = rv.ReferenceColCount,
            ReferenceColCount = rv.ReferenceRowCount,
            OmittedCellValue = rv.OmittedCellValue,
        };
    }

    private static ScalarValue TypeFunc(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        var value = args[0];

        // A RangeValue that resolves to exactly one cell -- a single-cell named range, or the
        // explicit A1:A1 syntax -- behaves exactly like a bare cell reference (=TYPE(A1)) in Excel:
        // it is not "an array", so TYPE must report the underlying value's own type, not 64. Only a
        // genuine multi-cell reference (still 64 -- see Type_ReturnsArrayCodeForRangeReferences) or
        // an actual array constant/array-returning result is "array" type 64. Gated on
        // RangeValue.IsSheetReference so a 1x1 array constant (e.g. ={5}, IsSheetReference false by
        // construction -- see FormulaEvaluator.EvaluateArrayConstant) still correctly reports 64.
        if (value is RangeValue { IsSheetReference: true, RowCount: 1, ColCount: 1 } single)
            value = single.Cells[0, 0];

        return value switch
        {
            ErrorValue => new NumberValue(16),
            RangeValue => new NumberValue(64),
            BoolValue  => new NumberValue(4),
            TextValue or DirectTextLiteralValue => new NumberValue(2),
            NumberValue or DateTimeValue => new NumberValue(1),
            BlankValue => new NumberValue(1),
            _ => new NumberValue(1)
        };
    }

    private static ScalarValue ErrorTypeFunc(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args[0] is RangeValue range) return ErrorTypeRange(range);
        return ErrorTypeScalar(args[0]);
    }

    private static RangeValue ErrorTypeRange(RangeValue range)
    {
        var cells = new ScalarValue[range.RowCount, range.ColCount];
        for (int r = 0; r < range.RowCount; r++)
            for (int c = 0; c < range.ColCount; c++)
                cells[r, c] = ErrorTypeScalar(range.Cells[r, c]);
        return new RangeValue(cells);
    }

    private static ScalarValue ErrorTypeScalar(ScalarValue value)
    {
        if (value is not ErrorValue ev) return ErrorValue.NA;
        return ev.Code switch
        {
            "#NULL!"  => new NumberValue(1),
            "#DIV/0!" => new NumberValue(2),
            "#VALUE!" => new NumberValue(3),
            "#REF!"   => new NumberValue(4),
            "#NAME?"  => new NumberValue(5),
            "#NUM!"   => new NumberValue(6),
            "#N/A"    => new NumberValue(7),
            "#GETTING_DATA" => new NumberValue(8),
            "#SPILL!" => new NumberValue(9),
            "#CONNECT!" => new NumberValue(10),
            "#BLOCKED!" => new NumberValue(11),
            "#UNKNOWN!" => new NumberValue(12),
            "#FIELD!" => new NumberValue(13),
            "#CALC!" => new NumberValue(14),
            _ => ErrorValue.NA
        };
    }
}
