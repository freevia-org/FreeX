using FreeX.Core.Model;

namespace FreeX.Core.Formula;

public sealed partial class FormulaEvaluator
{
    /// <summary>
    /// A function that takes values, such as ISBLANK, LEN or ABS, works cell by cell on an array
    /// given for one of its values. When that array comes from a reference past the used range,
    /// such as A:A, only the cells up to the used range are held (RangeValue.OmittedCellCount),
    /// and every cell past them has the same value. The result keeps the reference's size, and
    /// the value for those cells is the function's result for that one value, so
    /// SUMPRODUCT(--ISBLANK(A:A)) counts every blank cell of the column, as in Excel.
    /// </summary>
    private static ScalarValue WithLiftedOmittedCells(
        string functionName,
        BuiltInFunctions.FormulaFunction func,
        List<ScalarValue> args,
        IEvalContext context,
        ScalarValue result)
    {
        if (result is not RangeValue { OmittedCellCount: 0 } lifted ||
            !ExcelFunctionTable.TryGetByName(functionName, out var info) || info.ReturnClass != 'V')
            return result;

        RangeValue? source = null;
        for (var i = 0; i < args.Count; i++)
        {
            if (Unwrap(args[i]) is not RangeValue range)
                continue;
            // Every array argument must be a value argument past the used range, all of the same size.
            // A reference argument, as N's, takes an array computed from one cell by cell too,
            // such as N(+A:A); given the reference itself, N(A:A) is N of its first cell.
            var parameterClass = info.ParameterClass(i);
            if (range.OmittedCellCount == 0 ||
                !(parameterClass == 'V' || parameterClass == 'R' && !range.IsSheetReference))
                return result;
            if (source is null)
                source = range;
            else if (range.RowCount != source.RowCount || range.ColCount != source.ColCount ||
                     range.ReferenceRowCount != source.ReferenceRowCount ||
                     range.ReferenceColCount != source.ReferenceColCount)
                return result;
        }

        if (source is null || lifted.RowCount != source.RowCount || lifted.ColCount != source.ColCount)
            return result;

        var omittedArgs = new List<ScalarValue>(args.Count);
        foreach (var arg in args)
            omittedArgs.Add(Unwrap(arg) is RangeValue range ? range.OmittedValue : arg);
        var omitted = func(omittedArgs, context);
        return lifted with
        {
            ReferenceRowCount = source.ReferenceRowCount,
            ReferenceColCount = source.ReferenceColCount,
            OmittedCellValue = omitted is RangeValue ? ErrorValue.Value : omitted,
        };

        static ScalarValue Unwrap(ScalarValue value) => value is ReferencedScalarValue referenced ? referenced.Value : value;
    }
}
