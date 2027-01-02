using FreeX.Core.Model;

namespace FreeX.Core.Formula;

public static partial class BuiltInFunctions
{
    // Excel coerces a literal text "TRUE"/"FALSE" (case-insensitive) range_lookup argument to the
    // corresponding logical value, the same way it coerces text conditions in IF/IFS (see
    // FormulaEvaluator.ControlFlow.cs's TryCoerceCondition). Any other non-blank text is not a valid
    // logical value here and yields #VALUE! (returning null tells the caller to do so).
    // Excel coerces a blank lookup_value to 0 for an approximate-match comparison (VLOOKUP/HLOOKUP
    // approximate, MATCH match_type 1/-1, LOOKUP). Without this, ApproxLookupTypeClass(blank)
    // yields the dedicated "blank" class (0), which the "skip when the candidate's type class
    // differs from the lookup value's" filter then treats as never matching any numeric candidate
    // row -- so a genuinely blank lookup_value always missed an otherwise-valid approximate match
    // (R75-formula-lookup-vhx-4-2). This mirrors, for the LOOKUP-VALUE side, the same blank
    // coercion CompareScalar's CoerceBlankForCompare already applies on the CANDIDATE side; only
    // the type-class filter needed the equivalent fix here, since CompareScalar itself already
    // coerces a blank lookup value against a non-blank candidate correctly.
    // Internal (not private): FormulaEvaluator.LookupFastPaths.cs's direct-literal-range fast
    // paths for VLOOKUP/HLOOKUP/MATCH/LOOKUP (EvaluateLegacyLookupDirectTable/
    // EvaluateMatchDirectRange/EvaluateLookupDirectVectors) duplicate this same approximate-match
    // scan and need the identical blank-lookup-value coercion (R75-formula-lookup-vhx-4-2) --
    // reached even when the lookup_value argument is a single bare cell reference like "A1",
    // since TryAsRangeRef (the fast path's own bail-to-slow-path guard) only recognizes multi-cell
    // RangeRefNode/whole-row/whole-column shapes, not a plain CellRefNode.
    internal static int ApproxLookupClassForLookupValue(ScalarValue lookupValue) =>
        lookupValue is BlankValue ? ApproxLookupTypeClass(new NumberValue(0)) : ApproxLookupTypeClass(lookupValue);

    internal static bool? TryCoerceRangeLookupBool(ScalarValue v) => v switch
    {
        BoolValue b => b.Value,
        NumberValue n => n.Value != 0.0,
        DateTimeValue d => d.Value != 0.0,
        TextValue t when string.Equals(t.Value, "TRUE", StringComparison.OrdinalIgnoreCase) => true,
        TextValue t when string.Equals(t.Value, "FALSE", StringComparison.OrdinalIgnoreCase) => false,
        _ => null
    };

    private static ScalarValue Vlookup(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args[1] is ErrorValue e1) return e1;
        var table = args[1] is RangeValue tableRange
            ? tableRange
            : new RangeValue(new ScalarValue[1, 1] { { args[1] } });
        // A truly-omitted range_lookup (no 4th argument at all, e.g. VLOOKUP(A1,B:D,2)) defaults
        // to Excel's friendly TRUE (approximate match). An argument slot that is merely PRESENT
        // but blank -- a trailing comma (VLOOKUP(A1,B:D,2,)) or a genuinely blank-cell reference
        // -- is NOT the same as omitted: Excel coerces it to the logical natural-zero, FALSE
        // (exact match), which is the well-documented "leave range_lookup blank for exact match"
        // idiom. Substituting a real BoolValue(true) here (rather than BlankValue.Instance) for
        // the genuinely-absent case is what lets VlookupScalar tell the two apart below, since by
        // the time the argument reaches VlookupScalar a plain BlankValue can only mean
        // "present but blank" (mirrors IndexScalar's identical omitted-vs-blank column_num split).
        var rangeLookupArg = args.Count > 3 ? args[3] : new BoolValue(true);
        return MapScalarArgsGrowBroadcast([args[0], args[2], rangeLookupArg],
            values => VlookupScalar(values[0], table, values[1], values[2]));
    }

    private static ScalarValue VlookupScalar(ScalarValue lookupValue, RangeValue table, ScalarValue columnIndexValue, ScalarValue rangeLookupValue)
    {
        if (lookupValue is ErrorValue e0) return e0;
        if (columnIndexValue is ErrorValue e2) return e2;
        if (rangeLookupValue is ErrorValue e3) return e3;
        double rawCol = ToNumber(columnIndexValue);
        if (!double.IsFinite(rawCol) || rawCol > int.MaxValue) return ErrorValue.Value;
        int colIndex = (int)rawCol;
        bool rangeLookup;
        // By the time we get here, BlankValue can only mean the argument slot was PRESENT but
        // blank (trailing comma, or a genuinely blank-cell reference) -- Vlookup() above already
        // substitutes a real BoolValue(true) for the genuinely-omitted case -- so this coerces to
        // FALSE (exact match), not the friendly TRUE default (see Vlookup()'s comment).
        if (rangeLookupValue is BlankValue) rangeLookup = false;
        else
        {
            var coercedRangeLookup = TryCoerceRangeLookupBool(rangeLookupValue);
            if (coercedRangeLookup is null) return ErrorValue.Value;
            rangeLookup = coercedRangeLookup.Value;
        }

        if (colIndex < 1) return ErrorValue.Value;
        if (colIndex > (int)table.ColCount) return ErrorValue.Ref;

        if (rangeLookup)
        {
            // Approximate match: table is expected to be sorted ascending on the first column, but
            // Excel does not verify this and still returns a deterministic (non-error) result for
            // genuinely unsorted data rather than aborting on the first out-of-order value. Scan the
            // full column and keep the last row where first-col value <= lookupValue (matches the
            // no-early-break scan already used by the LOOKUP() vector form below).
            // Excel skips entries whose type class differs from the lookup value's type class
            // (text headers above numeric data do not abort the scan), but a genuinely blank cell
            // is coerced to 0/"" (like any other blank participating in a comparison) rather than
            // excluded outright, so it stays eligible as a candidate between real values.
            var vErr = ApproximateAscendingIndex((int)table.RowCount, i => table.At(i + 1, 1), lookupValue, out var bestRow0);
            if (vErr is not null) return vErr;
            if (bestRow0 < 0) return ErrorValue.NA;
            return table.At(bestRow0 + 1, colIndex);
        }
        else
        {
            // Exact match: error cells in the lookup column are skipped (verified against real Excel:
            // VLOOKUP(5,{h,#N/A,5...},..,FALSE) finds the 5), they neither match nor abort the scan.
            for (int r = 1; r <= table.RowCount; r++)
            {
                var cv = table.At(r, 1);
                if (cv is ErrorValue) continue;
                if (MatchExactLegacyLookup(cv, lookupValue))
                    return table.At(r, colIndex);
            }
            return ErrorValue.NA;
        }
    }

    /// <summary>
    /// Ascending approximate lookup (VLOOKUP/HLOOKUP/MATCH type 1/LOOKUP): returns the index of the
    /// last candidate &lt;= <paramref name="lookupValue"/>, or -1 when none qualifies. Returns a non-null
    /// error when the scanned vector holds an error cell (it poisons the lookup, like Excel).
    /// Excel does not scan linearly: it BINARY-searches, stopping at a mid element that equals the
    /// key (then taking the last consecutive duplicate). On sorted data both agree; on UNSORTED data
    /// the binary probe sequence decides the answer (verified against real Excel on random unsorted
    /// numeric vectors, 160/160 cases, and on an unsorted text currency table). When every candidate
    /// is a same-class, non-blank, non-error value the binary probe is emulated; otherwise (mixed
    /// types / blanks, whose Excel probe rules are more involved) the full-scan result is kept.
    /// </summary>
    internal static ScalarValue? ApproximateAscendingIndex(int count, Func<int, ScalarValue> get, ScalarValue lookupValue, out int best)
    {
        best = -1;
        var lookupClass = ApproxLookupClassForLookupValue(lookupValue);
        var homogeneous = true;
        for (var i = 0; i < count; i++)
        {
            var candidate = get(i);
            if (candidate is ErrorValue error) return error;
            if (candidate is BlankValue || ApproxLookupTypeClass(candidate) != lookupClass)
                homogeneous = false;
        }

        if (homogeneous)
        {
            int lo = 0, hi = count - 1;
            while (lo <= hi)
            {
                var mid = lo + ((hi - lo) >> 1);
                var cmp = CompareScalar(get(mid), lookupValue);
                if (cmp == 0)
                {
                    while (mid + 1 < count && CompareScalar(get(mid + 1), lookupValue) == 0) mid++;
                    best = mid;
                    return null;
                }

                if (cmp < 0) { best = mid; lo = mid + 1; }
                else hi = mid - 1;
            }

            return null;
        }

        for (var i = 0; i < count; i++)
        {
            var candidate = get(i);
            if (candidate is not BlankValue && ApproxLookupTypeClass(candidate) != lookupClass) continue;
            if (CompareScalar(candidate, lookupValue) <= 0)
                best = i;
        }

        return null;
    }

    /// <summary>
    /// MATCH(x, range, -1): Excel scans the vector LINEARLY from the top (verified against real Excel:
    /// 250/250 random unsorted vectors plus structured probes up to 5000 rows). The first candidate
    /// equal to the key wins immediately; the first candidate smaller than the key ends the scan, and
    /// the answer is the last candidate seen that was greater. Candidates of a different type class,
    /// blank cells and error cells are skipped (they neither match nor end the scan, and an error does
    /// not poison the result). Returns the 0-based index or -1 for #N/A.
    /// </summary>
    internal static int ApproximateDescendingIndex(int count, Func<int, ScalarValue> get, ScalarValue lookupValue)
    {
        var lookupClass = ApproxLookupClassForLookupValue(lookupValue);
        var best = -1;
        for (var i = 0; i < count; i++)
        {
            var candidate = get(i);
            if (candidate is ErrorValue || candidate is BlankValue) continue;
            if (ApproxLookupTypeClass(candidate) != lookupClass) continue;
            var cmp = CompareScalar(candidate, lookupValue);
            if (cmp == 0) return i;
            if (cmp < 0) break;
            best = i;
        }

        return best;
    }

    private static ScalarValue Hlookup(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args[1] is ErrorValue e1) return e1;
        var table = args[1] is RangeValue tableRange
            ? tableRange
            : new RangeValue(new ScalarValue[1, 1] { { args[1] } });
        // See Vlookup()'s comment: a truly-omitted range_lookup defaults to TRUE (approximate),
        // but a present-but-blank slot (trailing comma / blank-cell reference) must coerce to
        // FALSE instead, so substitute a real BoolValue(true) only for the genuinely-absent case.
        var rangeLookupArg = args.Count > 3 ? args[3] : new BoolValue(true);
        return MapScalarArgsGrowBroadcast([args[0], args[2], rangeLookupArg],
            values => HlookupScalar(values[0], table, values[1], values[2]));
    }

    private static ScalarValue HlookupScalar(ScalarValue lookupValue, RangeValue table, ScalarValue rowIndexValue, ScalarValue rangeLookupValue)
    {
        if (lookupValue is ErrorValue e0) return e0;
        if (rowIndexValue is ErrorValue e2) return e2;
        if (rangeLookupValue is ErrorValue e3) return e3;
        double rawRow = ToNumber(rowIndexValue);
        if (!double.IsFinite(rawRow) || rawRow > int.MaxValue) return ErrorValue.Value;
        int rowIndex = (int)rawRow;
        bool rangeLookup;
        // See VlookupScalar's comment: BlankValue here can only mean present-but-blank, so it
        // coerces to FALSE, not the friendly TRUE default.
        if (rangeLookupValue is BlankValue) rangeLookup = false;
        else
        {
            var coercedRangeLookup = TryCoerceRangeLookupBool(rangeLookupValue);
            if (coercedRangeLookup is null) return ErrorValue.Value;
            rangeLookup = coercedRangeLookup.Value;
        }

        if (rowIndex < 1) return ErrorValue.Value;
        if (rowIndex > (int)table.RowCount) return ErrorValue.Ref;

        if (rangeLookup)
        {
            // Approximate match: scan first row ascending, without aborting on the first
            // out-of-order value (see VlookupScalar for why: Excel still returns a deterministic
            // result for genuinely unsorted data instead of erroring on the first descending cell).
            // Skip entries whose type class differs from the lookup value's type class, but let a
            // genuinely blank cell through (see VlookupScalar) so it coerces to 0/"" instead of
            // being excluded outright.
            var hErr = ApproximateAscendingIndex((int)table.ColCount, i => table.At(1, i + 1), lookupValue, out var bestCol0);
            if (hErr is not null) return hErr;
            if (bestCol0 < 0) return ErrorValue.NA;
            return table.At(rowIndex, bestCol0 + 1);
        }
        else
        {
            // Exact match: error cells in the lookup row are skipped (see VlookupScalar).
            for (int c = 1; c <= table.ColCount; c++)
            {
                var cv = table.At(1, c);
                if (cv is ErrorValue) continue;
                if (MatchExactLegacyLookup(cv, lookupValue))
                    return table.At(rowIndex, c);
            }
            return ErrorValue.NA;
        }
    }

    private static ScalarValue Index(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args[0] is ErrorValue e0) return e0;
        var union = args[0] as UnionValue;
        if (union is not null)
        {
            // INDEX's reference form accepts nonadjacent areas on one worksheet only.
            var sheetName = union.Areas[0].SheetName ?? ctx.CurrentSheet?.Name;
            if (union.Areas.Any(area => !string.Equals(area.SheetName ?? ctx.CurrentSheet?.Name, sheetName, StringComparison.OrdinalIgnoreCase)))
                return ErrorValue.Value;
        }
        var table = args[0] is RangeValue tableRange
            ? tableRange
            : new RangeValue(new ScalarValue[1, 1] { { args[0] } });
        var columnArg = args.Count > 2 ? args[2] : BlankValue.Instance;
        var areaArg = args.Count > 3 ? args[3] : BlankValue.Instance;
        return MapScalarArgsGrowBroadcast([args[1], columnArg, areaArg],
            values => union is null
                ? IndexScalar(table, values[0], values[1], values[2], args.Count == 2)
                : IndexUnionScalar(union, values[0], values[1], values[2], args.Count == 2));
    }

    private static ScalarValue IndexUnionScalar(UnionValue union, ScalarValue row, ScalarValue column, ScalarValue area, bool singleIndexArgument)
    {
        if (row is ErrorValue rowError) return rowError;
        if (column is ErrorValue columnError) return columnError;
        if (area is ErrorValue areaError) return areaError;
        double rawArea = area is BlankValue ? 1 : ToNumber(area);
        if (!double.IsFinite(rawArea) || rawArea < int.MinValue || rawArea > int.MaxValue) return ErrorValue.Value;
        int areaIndex = (int)rawArea;
        if (areaIndex < 1) return ErrorValue.Value;
        if (areaIndex > union.Areas.Count) return ErrorValue.Ref;
        return IndexScalar(union.Areas[areaIndex - 1], row, column, BlankValue.Instance, singleIndexArgument);
    }

    private static ScalarValue IndexScalar(RangeValue table, ScalarValue rowValue, ScalarValue columnValue, ScalarValue areaValue, bool singleIndexArgument)
    {
        if (rowValue is ErrorValue e1) return e1;
        if (columnValue is ErrorValue e2) return e2;
        if (areaValue is ErrorValue e4) return e4;

        // area_num (4th, optional arg) selects among multiple unioned ranges in `reference`.
        // FreeX's RangeValue only ever represents a single area, so area 1 (or omitted) is the
        // only valid selector here; any other area_num is out of range per Excel's documented
        // #REF! behaviour for INDEX's reference form.
        if (areaValue is not BlankValue)
        {
            double rawAreaNum = ToNumber(areaValue);
            if (!double.IsFinite(rawAreaNum)) return ErrorValue.Value;
            if ((int)rawAreaNum != 1) return ErrorValue.Ref;
        }

        double rawRowNum = ToNumber(rowValue);
        if (!double.IsFinite(rawRowNum) || rawRowNum > int.MaxValue) return ErrorValue.Value;
        int rowNum = (int)rawRowNum;
        // An explicitly-blank column_num (trailing comma, or a genuine blank-cell reference)
        // coerces to 0 -- the same "spill the whole row" behaviour Excel gives INDEX(range,row_num,0)
        // -- mirroring row_num's own plain ToNumber(BlankValue)==0.0 coercion two lines above. This
        // is the exact symmetric counterpart of INDEX(range,,col_num) spilling the whole column.
        double rawColNum = ToNumber(columnValue);
        if (!double.IsFinite(rawColNum) || rawColNum > int.MaxValue) return ErrorValue.Value;
        int colNum = (int)rawColNum;

        // For a 1-D range with a single index argument, the index selects along the
        // only dimension (column for a 1-row range, row for a 1-column range).
        // For a genuine 2-D array (more than one row AND more than one column) with the
        // column_num argument omitted, modern Excel does NOT collapse to a single cell in
        // column 1 — it spills the whole selected row as a 1xN array (mirrors the explicit
        // INDEX(array, row_num, 0) / INDEX(array, row_num,) form below).
        // A reference past the used range, such as INDIRECT("A:A"), holds only the cells up to it;
        // its shape and bounds are those of the whole reference, and the cells past the held ones
        // are blank (RangeValue.ReferenceRowCount).
        if (singleIndexArgument)
        {
            if (table.ReferenceRowCount == 1) { colNum = rowNum; rowNum = 1; }
            else if (table.ReferenceColCount == 1) { colNum = 1; /* rowNum already correct */ }
            else { colNum = 0; }
        }

        // Negative indices → #VALUE! (out-of-range positive → #REF! per Excel)
        if (rowNum < 0) return ErrorValue.Value;
        if (colNum < 0) return ErrorValue.Value;
        if (rowNum > table.ReferenceRowCount) return ErrorValue.Ref;
        if (colNum > table.ReferenceColCount) return ErrorValue.Ref;

        if (rowNum == 0 && colNum == 0)
            return table;

        if (rowNum == 0)
        {
            var col = new ScalarValue[table.RowCount, 1];
            for (int r = 0; r < table.RowCount; r++)
                col[r, 0] = colNum <= table.ColCount ? table.Cells[r, colNum - 1] : BlankValue.Instance;
            // If the source table is a genuine worksheet reference, the selected column's
            // coordinates map to real cells too, so carry StartRow/StartCol/SheetName forward
            // (offset to the selected column) and mark it so ROW()/COLUMN() and
            // SUBTOTAL/AGGREGATE's hidden-row exclusion see the true position (mirrors OFFSET's
            // construction in FormulaEvaluator.References.cs). A computed-array base has no real
            // coordinates, so it must stay position-less.
            return table.IsSheetReference
                ? new RangeValue(col, table.StartRow, table.StartCol + (uint)(colNum - 1))
                {
                    SheetName = table.SheetName,
                    IsSheetReference = true,
                    ReferenceRowCount = table.ReferenceRowCount,
                }
                : new RangeValue(col);
        }

        if (colNum == 0)
        {
            var row = new ScalarValue[1, table.ColCount];
            for (int c = 0; c < table.ColCount; c++)
                row[0, c] = rowNum <= table.RowCount ? table.Cells[rowNum - 1, c] : BlankValue.Instance;
            // Same reasoning as the whole-column branch above, offset to the selected row.
            return table.IsSheetReference
                ? new RangeValue(row, table.StartRow + (uint)(rowNum - 1), table.StartCol)
                {
                    SheetName = table.SheetName,
                    IsSheetReference = true,
                    ReferenceColCount = table.ReferenceColCount,
                }
                : new RangeValue(row);
        }

        return rowNum <= table.RowCount && colNum <= table.ColCount
            ? table.At(rowNum, colNum)
            : BlankValue.Instance;
    }

    private static ScalarValue Match(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args[1] is ErrorValue e1) return e1;
        var table = args[1] is RangeValue tableRange
            ? tableRange
            : new RangeValue(new ScalarValue[1, 1] { { args[1] } });
        if (table.RowCount > 1 && table.ColCount > 1) return ErrorValue.NA;
        var matchTypeArg = args.Count > 2 ? args[2] : BlankValue.Instance;
        return MapScalarArgsGrowBroadcast([args[0], matchTypeArg],
            values => MatchScalar(values[0], table, values[1]));
    }

    private static ScalarValue MatchScalar(ScalarValue lookupValue, RangeValue table, ScalarValue matchTypeValue)
    {
        if (lookupValue is ErrorValue e0) return e0;
        if (matchTypeValue is ErrorValue e2) return e2;
        double rawMatchType = matchTypeValue is not BlankValue ? ToNumber(matchTypeValue) : 1;
        if (!double.IsFinite(rawMatchType)) return ErrorValue.NA;
        int matchType = (int)rawMatchType;
        if (matchType is not (-1 or 0 or 1)) return ErrorValue.NA;
        if (!LookupRangeVector.TryCreate(table, out var vector)) return ErrorValue.NA;

        if (matchType == 0)
        {
            // Exact match: error cells in the lookup array are skipped (see VlookupScalar).
            for (int i = 0; i < vector.Count; i++)
            {
                var candidate = vector[i];
                if (candidate is ErrorValue) continue;
                if (MatchExactLegacyLookup(candidate, lookupValue))
                    return new NumberValue(i + 1);
            }
            return ErrorValue.NA;
        }
        else if (matchType == 1)
        {
            // Ascending approximate: largest value <= lookupValue. Scan the whole vector without
            // aborting on the first out-of-order value (see VlookupScalar for why).
            // Skip entries whose type class differs from the lookup value's type class, but let a
            // genuinely blank entry through so it coerces to 0/"" instead of being excluded outright.
            var mErr = ApproximateAscendingIndex(vector.Count, i => vector[i], lookupValue, out var best);
            if (mErr is not null) return mErr;
            if (best < 0) return ErrorValue.NA;
            return new NumberValue(best + 1);
        }
        else // matchType == -1
        {
            // Descending approximate: smallest value >= lookupValue.
            // Assumes the lookup vector is sorted descending, matching Excel's contract, but scans
            // the whole vector without aborting on the first out-of-order value (see VlookupScalar).
            // Skip entries whose type class differs from the lookup value's type class, but let a
            // genuinely blank entry through so it coerces to 0/"" instead of being excluded outright.
            var best = ApproximateDescendingIndex(vector.Count, i => vector[i], lookupValue);
            if (best < 0) return ErrorValue.NA;
            return new NumberValue(best + 1);
        }
    }

    private static ScalarValue Lookup(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args[0] is ErrorValue e) return e;
        if (args[1] is ErrorValue e1) return e1;
        var lookupVec = args[1] is RangeValue lookupRange
            ? lookupRange
            : new RangeValue(new ScalarValue[1, 1] { { args[1] } });
        if (args.Count > 2 && args[2] is ErrorValue e2) return e2;

        if (args.Count == 2 && lookupVec.RowCount > 1 && lookupVec.ColCount > 1)
            return LookupArrayForm(args[0], lookupVec);

        // Excel refuses a two-dimensional result vector with #N/A. A two-dimensional lookup vector
        // is searched along its first row when it is wider than tall, otherwise along its first
        // column, as in the array form; the result still comes from the third argument.
        if (args.Count > 2 && args[2] is RangeValue { RowCount: > 1, ColCount: > 1 })
            return ErrorValue.NA;
        if (args.Count > 2 && lookupVec.RowCount > 1 && lookupVec.ColCount > 1)
        {
            var searched = lookupVec.ColCount > lookupVec.RowCount
                ? LookupRangeVector.Row(lookupVec, 0)
                : LookupRangeVector.Column(lookupVec, 0);
            return LookupVectorForm(args[0], searched, LookupValueVector.FromValue(args[2]));
        }

        if (LookupRangeVector.TryCreate(lookupVec, out var lookupVector))
        {
            var resultVector = args.Count > 2
                ? LookupValueVector.FromValue(args[2])
                : LookupValueVector.FromRangeVector(lookupVector);
            return LookupVectorForm(args[0], lookupVector, resultVector);
        }

        var lookupFlat = lookupVec.Flatten();
        var resultFlat = args.Count > 2
            ? (args[2] is RangeValue rv
                ? rv.Flatten()
                : new[] { args[2] })
            : lookupFlat;
        var lookupVal = args[0];
        var lErr = ApproximateAscendingIndex(lookupFlat.Count, i => lookupFlat[i], lookupVal, out var matchIdx);
        if (lErr is not null) return lErr;
        if (matchIdx < 0) return ErrorValue.NA;
        return matchIdx < resultFlat.Count ? resultFlat[matchIdx] : ErrorValue.NA;
    }

    private static ScalarValue LookupVectorForm(ScalarValue lookupVal, LookupRangeVector lookupVector, LookupValueVector resultVector)
    {
        var lvErr = ApproximateAscendingIndex(lookupVector.Count, i => lookupVector[i], lookupVal, out var matchIdx);
        if (lvErr is not null) return lvErr;

        if (matchIdx < 0) return ErrorValue.NA;
        return matchIdx < resultVector.Count ? resultVector[matchIdx] : ErrorValue.NA;
    }

    private static ScalarValue LookupArrayForm(ScalarValue lookupVal, RangeValue array)
    {
        bool searchFirstRow = array.ColCount > array.RowCount;
        var lookupVector = searchFirstRow
            ? LookupRangeVector.Row(array, 0)
            : LookupRangeVector.Column(array, 0);
        var resultVector = searchFirstRow
            ? LookupRangeVector.Row(array, array.RowCount - 1)
            : LookupRangeVector.Column(array, array.ColCount - 1);

        return LookupVectorForm(lookupVal, lookupVector, LookupValueVector.FromRangeVector(resultVector));
    }
}

