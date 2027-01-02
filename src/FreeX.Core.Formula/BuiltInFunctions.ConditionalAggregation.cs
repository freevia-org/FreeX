using FreeX.Core.Model;

namespace FreeX.Core.Formula;

public static partial class BuiltInFunctions
{
    // Excel rejects criteria longer than 255 UTF-16 code units, even when the value
    // comes from a cell or is assembled by concatenation.
    internal static bool IsConditionalCriteriaTooLong(ScalarValue criteria) =>
        criteria is TextValue { Value.Length: > 255 };

    // Conditional aggregation functions.

    // ── Array-criteria helpers ──────────────────────────────────────────────────
    //
    // Excel rule: when a *IF(S) function receives a range/array where a scalar
    // criteria value is expected, it evaluates element-by-element and returns an
    // array of results with the same shape.  SUMPRODUCT (and array formulas) then
    // consume that array.
    //
    // We detect the array-criteria case at the top of each function and dispatch
    // to a loop that substitutes each element in turn, collecting results into a
    // RangeValue of matching shape.  Scalar-criteria paths are byte-identical to
    // the previous behaviour.
    //
    // The *IF functions have one criteria slot. The *IFS functions may have several
    // array criteria, which broadcast together into a single result matrix.

    // ── SUMIF ──────────────────────────────────────────────────────────────────

    private static ScalarValue Sumif(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args[0] is ErrorValue rangeError) return rangeError;
        // Excel requires the range argument to be a genuine worksheet reference, not a
        // computed/array-constant value (e.g. {1,2,3} or TRANSPOSE(A1:A3)) — it returns
        // #VALUE! for those. RangeValue.IsSheetReference distinguishes the two (see the
        // same convention in BuiltInFunctions.Database.cs / BuiltInFunctions.Subtotal.cs).
        if (args[0] is not RangeValue { IsSheetReference: true } rangeArg) return ErrorValue.Value;
        var criteria = args[1];

        // Array-criteria: criteria is a range → return one result per element.
        // Check before validating the optional sum-range so the expansion path
        // handles its own validation per element.
        if (criteria is RangeValue criteriaArray)
            return ExpandConditionalArrayCriteria(criteriaArray, args, 1, ctx, Sumif);

        if (args.Count > 2 && args[2] is ErrorValue sumRangeError) return sumRangeError;
        if (args.Count > 2 && args[2] is not RangeValue { IsSheetReference: true }) return ErrorValue.Value;

        RangeValue? sumRange = args.Count > 2 ? (RangeValue)args[2] : null;
        if (IsConditionalCriteriaTooLong(criteria)) return ErrorValue.Value;
        var criteriaMatcher = CompileCriteriaAllowingErrors(criteria);

        double total = 0;
        int len = FlatCount(rangeArg);
        for (int i = 0; i < len; i++)
        {
            if (criteriaMatcher.Matches(CellAtFlatIndex(rangeArg, i)))
            {
                var sv = sumRange is not null
                    ? CellAtRelativeOffsetOrContext(sumRange, i / rangeArg.ColCount, i % rangeArg.ColCount, ctx)
                    : CellAtFlatIndex(rangeArg, i);
                if (sv is ErrorValue e) return e;
                if (TryCellNumber(sv, out double value)) total += value;
                else if (sv is BlankValue) { /* skip */ }
            }
        }
        return NumberResult(total);
    }

    // ── COUNTIF ────────────────────────────────────────────────────────────────

    private static ScalarValue Countif(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args[0] is ErrorValue rangeError) return rangeError;
        // Excel requires the range argument to be a genuine worksheet reference (see Sumif above).
        if (args[0] is not RangeValue { IsSheetReference: true } rangeArg) return ErrorValue.Value;
        var criteria = args[1];

        // Array-criteria: criteria is a range → return one result per element.
        if (criteria is RangeValue criteriaArray)
            return ExpandConditionalArrayCriteria(criteriaArray, args, 1, ctx, Countif);

        if (IsConditionalCriteriaTooLong(criteria)) return ErrorValue.Value;
        var criteriaMatcher = CompileCriteriaAllowingErrors(criteria);
        // The blank cells of a reference past the used range, such as INDIRECT("A:A"), are not
        // held in the range; they count when the criteria match a blank cell.
        long omittedBlanks = rangeArg.OmittedBlankCellCount > 0 && criteriaMatcher.Matches(BlankValue.Instance)
            ? rangeArg.OmittedBlankCellCount
            : 0;
        return new NumberValue(CountMatchingCells(rangeArg, criteriaMatcher) + omittedBlanks);
    }

    // ── AVERAGEIF ──────────────────────────────────────────────────────────────

    private static ScalarValue Averageif(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args[0] is ErrorValue rangeError) return rangeError;
        // Excel requires the range argument to be a genuine worksheet reference (see Sumif above).
        if (args[0] is not RangeValue { IsSheetReference: true } rangeArg) return ErrorValue.Value;
        var criteria = args[1];

        // Array-criteria: criteria is a range → return one result per element.
        if (criteria is RangeValue criteriaArray)
            return ExpandConditionalArrayCriteria(criteriaArray, args, 1, ctx, Averageif);

        if (args.Count > 2 && args[2] is ErrorValue avgRangeError) return avgRangeError;
        if (args.Count > 2 && args[2] is not RangeValue { IsSheetReference: true }) return ErrorValue.Value;

        RangeValue? avgRange = args.Count > 2 ? (RangeValue)args[2] : null;
        if (IsConditionalCriteriaTooLong(criteria)) return ErrorValue.Value;
        var criteriaMatcher = CompileCriteriaAllowingErrors(criteria);

        double total = 0;
        int count = 0;
        int len = FlatCount(rangeArg);
        for (int i = 0; i < len; i++)
        {
            if (criteriaMatcher.Matches(CellAtFlatIndex(rangeArg, i)))
            {
                var sv = avgRange is not null
                    ? CellAtRelativeOffsetOrContext(avgRange, i / rangeArg.ColCount, i % rangeArg.ColCount, ctx)
                    : CellAtFlatIndex(rangeArg, i);
                if (sv is ErrorValue e) return e;
                if (TryCellNumber(sv, out double value)) { total += value; count++; }
            }
        }
        if (count == 0) return ErrorValue.DivByZero;
        return NumberResult(total / count);
    }

    // ── SUMIFS ─────────────────────────────────────────────────────────────────

    private static ScalarValue Sumifs(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args[0] is ErrorValue sumRangeError) return sumRangeError;
        if (args[0] is not RangeValue { IsSheetReference: true } sumRange) return ErrorValue.Value;
        if (args.Count < 3 || (args.Count - 1) % 2 != 0) return ErrorValue.Value;

        // Array-criteria: any criteria-value slot holds a range → expand element-wise. Multiple
        // array criteria broadcast together into one matrix. Criteria-value slots for SUMIFS are at
        // indices 2, 4, 6, … (step 2).
        var arrayCriteriaArgs = FindAllArrayCriteriaArgs(args, firstCriteriaArgIndex: 2, criteriaArgStep: 2);
        if (arrayCriteriaArgs is { Count: > 0 })
            return ExpandConditionalArrayCriteriaMulti(args, arrayCriteriaArgs, ctx, Sumifs);

        int pairCount = (args.Count - 1) / 2;
        if (TryCreateConditionalCriteriaSet(args, 1, pairCount, sumRange, out var criteriaSet) is { } pairError)
            return pairError;

        double total = 0;
        for (int r = 0; r < sumRange.RowCount; r++)
        {
            for (int c = 0; c < sumRange.ColCount; c++)
            {
                if (!criteriaSet.Includes(r, c)) continue;

                var sumValue = sumRange.Cells[r, c];
                if (sumValue is ErrorValue e) return e;
                if (TryCellNumber(sumValue, out double value)) total += value;
            }
        }
        return NumberResult(total);
    }

    // ── COUNTIFS ───────────────────────────────────────────────────────────────

    private static ScalarValue Countifs(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args.Count < 2 || args.Count % 2 != 0) return ErrorValue.Value;

        // Array-criteria: criteria-value slots for COUNTIFS are at indices 1, 3, 5, … (step 2).
        var arrayCriteriaArgs = FindAllArrayCriteriaArgs(args, firstCriteriaArgIndex: 1, criteriaArgStep: 2);
        if (arrayCriteriaArgs is { Count: > 0 })
            return ExpandConditionalArrayCriteriaMulti(args, arrayCriteriaArgs, ctx, Countifs);

        int pairCount = args.Count / 2;
        if (TryCreateConditionalCriteriaSet(args, 0, pairCount, null, out var criteriaSet) is { } pairError)
            return pairError;

        int count = 0;
        var shapeRange = criteriaSet.ShapeRange;
        for (int r = 0; r < shapeRange.RowCount; r++)
        {
            for (int c = 0; c < shapeRange.ColCount; c++)
            {
                if (criteriaSet.Includes(r, c)) count++;
            }
        }
        return new NumberValue(count + criteriaSet.OmittedMatchingBlankCount());
    }

    // ── AVERAGEIFS ─────────────────────────────────────────────────────────────

    private static ScalarValue Averageifs2(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args[0] is ErrorValue avgRangeError) return avgRangeError;
        if (args[0] is not RangeValue { IsSheetReference: true } avgRange) return ErrorValue.Value;
        if (args.Count < 3 || (args.Count - 1) % 2 != 0) return ErrorValue.Value;

        // Array-criteria: criteria-value slots for AVERAGEIFS are at indices 2, 4, 6, … (step 2).
        var arrayCriteriaArgs = FindAllArrayCriteriaArgs(args, firstCriteriaArgIndex: 2, criteriaArgStep: 2);
        if (arrayCriteriaArgs is { Count: > 0 })
            return ExpandConditionalArrayCriteriaMulti(args, arrayCriteriaArgs, ctx, Averageifs2);

        int pairCount = (args.Count - 1) / 2;
        if (TryCreateConditionalCriteriaSet(args, 1, pairCount, avgRange, out var criteriaSet) is { } pairError)
            return pairError;

        double total = 0;
        int count = 0;
        for (int r = 0; r < avgRange.RowCount; r++)
        {
            for (int c = 0; c < avgRange.ColCount; c++)
            {
                if (!criteriaSet.Includes(r, c)) continue;

                var avgValue = avgRange.Cells[r, c];
                if (avgValue is ErrorValue e) return e;
                if (TryCellNumber(avgValue, out double value)) { total += value; count++; }
            }
        }
        if (count == 0) return ErrorValue.DivByZero;
        return NumberResult(total / count);
    }

    // ── MAXIFS ─────────────────────────────────────────────────────────────────

    // R97-union-deferred-backlog: MAXIFS/MINIFS (like SUMIFS/COUNTIFS/AVERAGEIFS) pair max_range
    // with one or more criteria_range arguments that must be the EXACT SAME SHAPE, then evaluate
    // element-by-element at matching (r,c) positions (TryCreateConditionalCriteriaSet below). A
    // parenthesized union argument (e.g. (A1:A5,C1:C5)) is deliberately NOT in
    // FormulaEvaluator.FunctionClassification.cs's UnionMaterializableRangeFunctions for these:
    // MaterializeUnionRangeValue collapses every area into one synthetic Nx1 column, which would
    // only be shape-safe if EVERY range argument (max_range AND every criteria_range) were
    // independently materialized from an IDENTICALLY-shaped union (same area boundaries, same
    // area order) -- the per-argument choke point in FormulaEvaluator.Functions.cs has no way to
    // enforce or even detect that cross-argument agreement, so materializing one argument at a
    // time (the mechanism every other UnionMaterializableRangeFunctions member relies on) could
    // silently misalign max_range's synthetic row N against a same-shaped-only-by-coincidence
    // criteria_range's row N belonging to a different original area. Real per-area pairing would
    // need a bespoke union-aware loop (materialize only when every argument's union has matching
    // area shapes, else #VALUE!) -- out of scope for the shared choke point.
    // A union max_range/criteria_range argument therefore still reaches this function body as a
    // raw UnionValue (not a RangeValue), which the `args[0] is not RangeValue` guard below turns
    // into #VALUE!. This engine has no live-Excel access to reverify interactively here, but it
    // matches Microsoft's documented constraint that every criteria_range must be the "same size
    // and shape" as max_range/sum_range -- a bare multi-area union has no single well-defined
    // shape to compare against, so #VALUE! is the Excel-consistent outcome pending a real-Excel
    // spot-check. See R97_MaxifsMinifsUnionDeferredTests for the pinned current behavior.
    private static ScalarValue Maxifs(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args[0] is ErrorValue maxRangeError) return maxRangeError;
        if (args[0] is not RangeValue { IsSheetReference: true } maxRange) return ErrorValue.Value;
        if (args.Count < 3 || (args.Count - 1) % 2 != 0) return ErrorValue.Value;

        // Array-criteria: criteria-value slots for MAXIFS are at indices 2, 4, 6, … (step 2).
        var arrayCriteriaArgs = FindAllArrayCriteriaArgs(args, firstCriteriaArgIndex: 2, criteriaArgStep: 2);
        if (arrayCriteriaArgs is { Count: > 0 })
            return ExpandConditionalArrayCriteriaMulti(args, arrayCriteriaArgs, ctx, Maxifs);

        int pairCount = (args.Count - 1) / 2;
        if (TryCreateConditionalCriteriaSet(args, 1, pairCount, maxRange, out var criteriaSet) is { } pairError)
            return pairError;

        double best = 0;
        bool found = false;
        for (int r = 0; r < maxRange.RowCount; r++)
        {
            for (int c = 0; c < maxRange.ColCount; c++)
            {
                if (!criteriaSet.Includes(r, c)) continue;

                var maxValue = maxRange.Cells[r, c];
                if (maxValue is ErrorValue e) return e;
                if (TryCellNumber(maxValue, out double value))
                {
                    if (!found || value > best) best = value;
                    found = true;
                }
            }
        }
        return NumberResult(best);
    }

    // ── MINIFS ─────────────────────────────────────────────────────────────────

    private static ScalarValue Minifs(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args[0] is ErrorValue minRangeError) return minRangeError;
        if (args[0] is not RangeValue { IsSheetReference: true } minRange) return ErrorValue.Value;
        if (args.Count < 3 || (args.Count - 1) % 2 != 0) return ErrorValue.Value;

        // Array-criteria: criteria-value slots for MINIFS are at indices 2, 4, 6, … (step 2).
        var arrayCriteriaArgs = FindAllArrayCriteriaArgs(args, firstCriteriaArgIndex: 2, criteriaArgStep: 2);
        if (arrayCriteriaArgs is { Count: > 0 })
            return ExpandConditionalArrayCriteriaMulti(args, arrayCriteriaArgs, ctx, Minifs);

        int pairCount = (args.Count - 1) / 2;
        if (TryCreateConditionalCriteriaSet(args, 1, pairCount, minRange, out var criteriaSet) is { } pairError)
            return pairError;

        double best = 0;
        bool found = false;
        for (int r = 0; r < minRange.RowCount; r++)
        {
            for (int c = 0; c < minRange.ColCount; c++)
            {
                if (!criteriaSet.Includes(r, c)) continue;

                var minValue = minRange.Cells[r, c];
                if (minValue is ErrorValue e) return e;
                if (TryCellNumber(minValue, out double value))
                {
                    if (!found || value < best) best = value;
                    found = true;
                }
            }
        }
        return NumberResult(best);
    }

    // ── Array-criteria expansion ────────────────────────────────────────────────

    /// <summary>
    /// Iterate over every element of <paramref name="criteriaArray"/>, substitute
    /// it at <paramref name="criteriaArgIndex"/> in <paramref name="args"/>, call
    /// <paramref name="scalarFunc"/>, and collect results into a RangeValue of the
    /// same shape.  Used by all *IF(S) functions when their criteria argument is a
    /// multi-cell range.
    /// </summary>
    private static ScalarValue ExpandConditionalArrayCriteria(
        RangeValue criteriaArray,
        IReadOnlyList<ScalarValue> args,
        int criteriaArgIndex,
        IEvalContext ctx,
        Func<IReadOnlyList<ScalarValue>, IEvalContext, ScalarValue> scalarFunc)
    {
        int rows = criteriaArray.RowCount;
        int cols = criteriaArray.ColCount;
        var resultCells = new ScalarValue[rows, cols];
        var argumentBuffer = CopyArguments(args);
        for (int r = 0; r < rows; r++)
        {
            for (int c = 0; c < cols; c++)
            {
                argumentBuffer[criteriaArgIndex] = criteriaArray.Cells[r, c];
                resultCells[r, c] = scalarFunc(argumentBuffer, ctx);
            }
        }
        return new RangeValue(resultCells);
    }

    /// <summary>
    /// Find every criteria-value slot (starting at <paramref name="firstCriteriaArgIndex"/>, stepping
    /// by <paramref name="criteriaArgStep"/>) that holds a RangeValue. These array criteria broadcast
    /// together into a single result instead of nesting.
    /// </summary>
    private static List<int>? FindAllArrayCriteriaArgs(
        IReadOnlyList<ScalarValue> args,
        int firstCriteriaArgIndex,
        int criteriaArgStep)
    {
        List<int>? indexes = null;
        for (int i = firstCriteriaArgIndex; i < args.Count; i += criteriaArgStep)
        {
            if (args[i] is RangeValue)
                (indexes ??= new List<int>(1)).Add(i);
        }
        return indexes;
    }

    /// <summary>
    /// Expand a *IFS function that has one or more array-criteria slots. Excel broadcasts the array
    /// criteria together: a 2x1 criterion and a 1x3 criterion produce a 2x3 result. Each result cell
    /// substitutes the per-cell scalar for every array-criteria slot and calls the scalar function,
    /// so multiple array criteria yield one flat matrix rather than nested ranges.
    /// </summary>
    private static ScalarValue ExpandConditionalArrayCriteriaMulti(
        IReadOnlyList<ScalarValue> args,
        IReadOnlyList<int> criteriaArgIndexes,
        IEvalContext ctx,
        Func<IReadOnlyList<ScalarValue>, IEvalContext, ScalarValue> scalarFunc)
    {
        int rows = 1, cols = 1;
        foreach (var idx in criteriaArgIndexes)
        {
            var array = (RangeValue)args[idx];
            if (!CanBroadcastDimension(rows, array.RowCount) || !CanBroadcastDimension(cols, array.ColCount))
                return ErrorValue.Value;
            rows = Math.Max(rows, array.RowCount);
            cols = Math.Max(cols, array.ColCount);
        }

        var resultCells = new ScalarValue[rows, cols];
        var argumentBuffer = CopyArguments(args);
        for (int r = 0; r < rows; r++)
        {
            for (int c = 0; c < cols; c++)
            {
                foreach (var idx in criteriaArgIndexes)
                {
                    var array = (RangeValue)args[idx];
                    argumentBuffer[idx] = array.Cells[array.RowCount == 1 ? 0 : r, array.ColCount == 1 ? 0 : c];
                }
                resultCells[r, c] = scalarFunc(argumentBuffer, ctx);
            }
        }
        return new RangeValue(resultCells);
    }

    private static ScalarValue[] CopyArguments(IReadOnlyList<ScalarValue> args)
    {
        var copy = new ScalarValue[args.Count];
        for (int i = 0; i < args.Count; i++)
            copy[i] = args[i];
        return copy;
    }

    private static bool CanBroadcastDimension(int a, int b) => a == b || a == 1 || b == 1;

    private readonly struct ConditionalCriteriaPair
    {
        public ConditionalCriteriaPair(RangeValue range, CriteriaMatcher criteria)
        {
            Range = range;
            Criteria = criteria;
        }

        public RangeValue Range { get; }
        public CriteriaMatcher Criteria { get; }
    }

    private readonly struct ConditionalCriteriaSet
    {
        private readonly ConditionalCriteriaPair[] _pairs;

        public ConditionalCriteriaSet(RangeValue shapeRange, ConditionalCriteriaPair[] pairs)
        {
            ShapeRange = shapeRange;
            _pairs = pairs;
        }

        public RangeValue ShapeRange { get; }

        // The cells of the references past the held ones (see RangeValue.ReferenceRowCount) that
        // every criterion includes: they are blank in every range when the ranges are the same
        // size both as held and as references.
        public long OmittedMatchingBlankCount()
        {
            var omitted = ShapeRange.OmittedBlankCellCount;
            if (omitted <= 0)
                return 0;
            foreach (var pair in _pairs)
            {
                if (pair.Range.ReferenceRowCount != ShapeRange.ReferenceRowCount ||
                    pair.Range.ReferenceColCount != ShapeRange.ReferenceColCount ||
                    !pair.Criteria.Matches(BlankValue.Instance))
                    return 0;
            }
            return omitted;
        }

        public bool Includes(int row, int col)
        {
            for (int i = 0; i < _pairs.Length; i++)
            {
                var pair = _pairs[i];
                if (!pair.Criteria.Matches(pair.Range.Cells[row, col]))
                    return false;
            }

            return true;
        }
    }

    private static ErrorValue? TryCreateConditionalCriteriaSet(
        IReadOnlyList<ScalarValue> args,
        int firstCriteriaRangeIndex,
        int pairCount,
        RangeValue? requiredShape,
        out ConditionalCriteriaSet criteriaSet)
    {
        criteriaSet = default;
        var pairs = new ConditionalCriteriaPair[pairCount];
        var shapeRange = requiredShape;

        for (int p = 0; p < pairCount; p++)
        {
            int rangeIndex = firstCriteriaRangeIndex + p * 2;
            int criteriaIndex = rangeIndex + 1;

            if (args[rangeIndex] is ErrorValue rangeError) return rangeError;
            if (args[rangeIndex] is not RangeValue { IsSheetReference: true } criteriaRange) return ErrorValue.Value;

            shapeRange ??= criteriaRange;
            if (!SameShape(shapeRange, criteriaRange)) return ErrorValue.Value;

            var criteria = args[criteriaIndex];
            if (IsConditionalCriteriaTooLong(criteria)) return ErrorValue.Value;
            pairs[p] = new ConditionalCriteriaPair(criteriaRange, CompileCriteriaAllowingErrors(criteria));
        }

        criteriaSet = new ConditionalCriteriaSet(shapeRange!, pairs);
        return null;
    }

    private static int CountMatchingCells(RangeValue range, CriteriaMatcher criteria)
    {
        int count = 0;
        for (int r = 0; r < range.RowCount; r++)
            for (int c = 0; c < range.ColCount; c++)
                if (criteria.Matches(range.Cells[r, c]))
                    count++;
        return count;
    }

    private static int FlatCount(RangeValue range) => range.RowCount * range.ColCount;

    private static ScalarValue CellAtFlatIndex(RangeValue range, int index)
    {
        int row = index / range.ColCount;
        int col = index - (row * range.ColCount);
        return range.Cells[row, col];
    }

    private static ScalarValue CellAtRelativeOffsetOrContext(RangeValue range, int rowOffset, int colOffset, IEvalContext ctx)
    {
        if (rowOffset < range.RowCount && colOffset < range.ColCount)
            return range.Cells[rowOffset, colOffset];

        var row = range.StartRow + (uint)rowOffset;
        var col = range.StartCol + (uint)colOffset;
        return !string.IsNullOrEmpty(range.SheetName)
            ? ctx.GetCellValue(range.SheetName, row, col)
            : ctx.GetCellValue(row, col);
    }
}
