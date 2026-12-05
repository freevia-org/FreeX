using FreeW.Core.Model;

namespace FreeW.App.Presentation.DocumentView;

internal static class TableIntrinsicAutoFitAllocator
{
    private readonly record struct IntrinsicCellConstraint(int Start, int Span, double Minimum, double Maximum, double? Preferred, double? Percent);

    /// <summary>
    /// Allocates from explicit minimum/maximum measurements. This does not reinterpret the legacy
    /// unwrapped <see cref="TableCellContentMeasurement.ContentWidthDip"/> as a nonbreaking minimum.
    /// Typed cell preferences retain their unit until the final used table width is selected.
    /// The returned widths and supplied insets use the same nominal grid space.
    /// </summary>
    public static TableIntrinsicAutoFitPlan? Build(
        Table table,
        double availableWidthDip,
        IReadOnlyList<TableCellIntrinsicWidth> measurements,
        double? containingWidthDip = null,
        bool requirementsOnly = false)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(measurements);
        RequireWidth(availableWidthDip, nameof(availableWidthDip));
        if (containingWidthDip is { } containing) RequireWidth(containing, nameof(containingWidthDip));
        if (table.AutoFit != AutoFitMode.Contents
            || table.Rows.SelectMany(row => row.Cells).Any(cell => cell.TextDirection != CellTextDirection.Horizontal))
            return null;

        var columnCount = Math.Max(table.ColumnWidthsPt.Count, TableGridProjection.TableWidth(table));
        if (columnCount > TableColumnLayoutPlanner.MaximumLaidOutColumns)
            throw new ArgumentOutOfRangeException(nameof(table), "The table exceeds the supported logical grid size.");
        var measured = IndexIntrinsicMeasurements(table, measurements);
        if (columnCount == 0)
            return new TableIntrinsicAutoFitPlan(Array.Empty<double>(), false);

        var widths = new double[columnCount];
        for (var column = 0; column < table.ColumnWidthsPt.Count; column++)
            widths[column] = PointsToIntrinsicDip(table.ColumnWidthsPt[column], nameof(table));
        var constraints = new List<IntrinsicCellConstraint>();
        var firstPreferences = new IntrinsicCellConstraint?[columnCount];
        for (var rowIndex = 0; rowIndex < table.Rows.Count; rowIndex++)
        {
            foreach (var projected in TableGridProjection.ProjectRow(table.Rows[rowIndex]))
            {
                var cell = projected.Cell;
                if (cell.VerticalMerge == VerticalMergeState.Continue)
                    continue;
                if (!measured.TryGetValue((rowIndex, projected.CellIndex), out var item))
                    throw new ArgumentException("Every visible physical cell requires an intrinsic measurement.", nameof(measurements));
                var inset = AddIntrinsicWidths(item.LeftInsetDip, item.RightInsetDip);
                var minimum = AddIntrinsicWidths(item.MinContentWidthDip, inset);
                var maximum = AddIntrinsicWidths(item.MaxContentWidthDip, inset);
                var preferred = cell.WidthPt is { } points
                    ? PointsToIntrinsicDip(points, nameof(table)) : (double?)null;
                if (preferred == 0)
                    preferred = null;
                var percent = cell.PreferredWidth is { Kind: TableCellWidthKind.Percent } relative ? relative.Value : (double?)null;
                if (percent is { } percentage) RequireWidth(percentage, nameof(table));
                var span = TableGridProjection.SpanWithinWidth(projected, columnCount);
                var constraint = new IntrinsicCellConstraint(projected.StartColumn, span, minimum, maximum, preferred, percent);
                constraints.Add(constraint);
                if (span == 1)
                {
                    widths[projected.StartColumn] = Math.Max(widths[projected.StartColumn], maximum);
                    if (preferred is not null || percent is not null)
                        firstPreferences[projected.StartColumn] ??= constraint;
                }
            }
        }

        // A first explicit cell preference overrides the unwrapped maximum for that column. It is
        // still soft: the content minima below can require more width than that preference.
        for (var column = 0; column < columnCount; column++)
            if (firstPreferences[column]?.Preferred is { } preferred)
                widths[column] = preferred;
        foreach (var constraint in constraints.Where(item => item.Span > 1))
            GrowIntrinsicSpan(widths, constraint, constraint.Preferred ?? constraint.Maximum);
        foreach (var constraint in constraints)
            GrowIntrinsicSpan(widths, constraint, constraint.Minimum);

        // Prefix-width constraints are forward edges: P[end] >= P[start] + minimum. Their longest
        // paths give a feasible minimum-total grid, even for overlapping merged spans. The ordinary
        // candidate above retains the existing widest-column deficit policy; this minimum grid is
        // needed only when shrinking that candidate requires redistribution rather than scaling.
        var minimumWidths = MinimumIntrinsicGrid(columnCount, constraints);
        var minimumTotal = SumIntrinsicWidths(minimumWidths);
        var candidateTotal = SumIntrinsicWidths(widths);
        var hasPercentages = constraints.Any(item => item.Percent is not null);
        var naturalTotal = hasPercentages
            ? PercentageNaturalWidth(table, columnCount, constraints, candidateTotal) : candidateTotal;
        var preferredTotal = table.PreferredWidthPt is { } tablePoints
            ? PointsToIntrinsicDip(tablePoints, nameof(table)) : 0;
        if (preferredTotal == 0 && table.ColumnWidthsPt.Count == columnCount)
            preferredTotal = SumIntrinsicWidths(table.ColumnWidthsPt.Select(points => PointsToIntrinsicDip(points, nameof(table))));
        if (requirementsOnly)
            return new TableIntrinsicAutoFitPlan(Array.Empty<double>(), false)
            {
                MinimumRequiredWidthDip = minimumTotal, NaturalWidthDip = naturalTotal, PreferredWidthDip = preferredTotal,
            };
        if (table.PreferredWidthPercent is { } tablePercent)
        {
            RequireWidth(tablePercent, nameof(table));
            // tblW pct uses the containing region; tcW pct below uses this table's final nominal grid.
            preferredTotal = (containingWidthDip ?? availableWidthDip) * (tablePercent / 100);
            RequireWidth(preferredTotal, nameof(table));
        }
        var target = Math.Min(availableWidthDip, Math.Max(minimumTotal, preferredTotal > 0 ? preferredTotal : naturalTotal));
        if (hasPercentages)
        {
            // Select the final table base before resolving percentages. Both minimum-driven expansion
            // and the available-width cap therefore feed the same base used by the painted columns.
            Array.Clear(widths);
            for (var column = 0; column < table.ColumnWidthsPt.Count; column++)
                widths[column] = PointsToIntrinsicDip(table.ColumnWidthsPt[column], nameof(table));
            foreach (var constraint in constraints.Where(item => item.Span == 1))
                widths[constraint.Start] = Math.Max(widths[constraint.Start], constraint.Maximum);
            for (var column = 0; column < columnCount; column++)
                if (firstPreferences[column] is { } preference)
                    widths[column] = ResolvePreference(preference, target) ?? widths[column];
            foreach (var constraint in constraints.Where(item => item.Span > 1))
                GrowIntrinsicSpan(widths, constraint, ResolvePreference(constraint, target) ?? constraint.Maximum);
            foreach (var constraint in constraints)
                GrowIntrinsicSpan(widths, constraint, constraint.Minimum);
            candidateTotal = SumIntrinsicWidths(widths);
        }

        if (minimumTotal > availableWidthDip)
        {
            // This compression is observable in the result. It is not a claim that the content fits,
            // and grants no permission to resize text, images or the authored table properties.
            ScaleIntrinsicWidths(widths, availableWidthDip);
        }
        else if (candidateTotal > target)
        {
            ShrinkIntrinsicSlack(widths, constraints, target);
            candidateTotal = SumIntrinsicWidths(widths);
            if (candidateTotal > target)
            {
                // Both endpoints satisfy every linear span minimum. Their convex combination also
                // does, while fitting the target exactly. No feasible minimum is scaled away.
                var fraction = (target - minimumTotal) / (candidateTotal - minimumTotal);
                for (var column = 0; column < columnCount; column++)
                    widths[column] = minimumWidths[column] + Math.Clamp(fraction, 0, 1) * (widths[column] - minimumWidths[column]);
            }
        }
        else if (candidateTotal < target)
        {
            if (candidateTotal > 0)
                ScaleIntrinsicWidths(widths, target);
            else
                Array.Fill(widths, target / columnCount);
        }

        var forcedWrapping = constraints.Any(item => SumIntrinsicSpan(widths, item.Start, item.Span) < item.Minimum);
        return new TableIntrinsicAutoFitPlan(Array.AsReadOnly(widths), forcedWrapping)
        {
            MinimumRequiredWidthDip = minimumTotal,
            NaturalWidthDip = naturalTotal,
            PreferredWidthDip = preferredTotal,
        };
    }

    private static double? ResolvePreference(IntrinsicCellConstraint item, double tableWidth)
    {
        if (item.Percent is not { } percent) return item.Preferred;
        // Every span is at most the table width. Above 100%, the feasible soft target is the span's
        // whole-table upper bound; compare symbolically to avoid overflowing a finite authored value.
        return percent >= 100 ? tableWidth : (percent / 100) * tableWidth;
    }

    private static double PercentageNaturalWidth(Table table, int columns,
        IReadOnlyList<IntrinsicCellConstraint> constraints, double unqualifiedNatural)
    {
        var endingAt = constraints.ToLookup(item => item.Start + item.Span);
        var grid = new double[columns];
        for (var column = 0; column < table.ColumnWidthsPt.Count; column++)
            grid[column] = PointsToIntrinsicDip(table.ColumnWidthsPt[column], nameof(table));
        bool Feasible(double total)
        {
            var prefix = new double[columns + 1];
            for (var end = 1; end <= columns; end++)
            {
                if (grid[end - 1] > total - prefix[end - 1]) return false;
                prefix[end] = prefix[end - 1] + grid[end - 1];
                foreach (var item in endingAt[end])
                {
                    var required = Math.Max(item.Minimum, item.Preferred ?? item.Maximum);
                    if (item.Percent is { } percent)
                    {
                        if (percent > 100 && total > 0) return false;
                        required = Math.Max(required, ResolvePreference(item, total)!.Value);
                    }
                    if (required > total - prefix[item.Start]) return false;
                    prefix[end] = Math.Max(prefix[end], prefix[item.Start] + required);
                }
            }
            return true;
        }
        if (Feasible(unqualifiedNatural)) return unqualifiedNatural;
        // Contradictory preferences (including disjoint percentages over 100%) remain soft. They
        // cannot force an infinite natural width or rewrite the authored units to normalized shares.
        if (!Feasible(double.MaxValue)) return unqualifiedNatural;
        // Each forward-path requirement is affine in T. The feasible upper endpoint excludes
        // contradictory path slopes above one; search the finite ordered double domain rather
        // than using a geometric growth loop, iteration count or fitted convergence epsilon.
        var low = BitConverter.DoubleToInt64Bits(unqualifiedNatural);
        var high = BitConverter.DoubleToInt64Bits(double.MaxValue);
        while (low < high)
        {
            var mid = low + (high - low) / 2;
            if (Feasible(BitConverter.Int64BitsToDouble(mid))) high = mid;
            else low = mid + 1;
        }
        return BitConverter.Int64BitsToDouble(low);
    }

    private static Dictionary<(int Row, int Cell), TableCellIntrinsicWidth> IndexIntrinsicMeasurements(
        Table table, IReadOnlyList<TableCellIntrinsicWidth> measurements)
    {
        var result = new Dictionary<(int Row, int Cell), TableCellIntrinsicWidth>();
        foreach (var item in measurements)
        {
            if (item.RowIndex < 0 || item.RowIndex >= table.Rows.Count
                || item.CellIndex < 0 || item.CellIndex >= table.Rows[item.RowIndex].Cells.Count)
                throw new ArgumentOutOfRangeException(nameof(measurements), "A measurement does not address a cell of this table.");
            RequireWidth(item.MinContentWidthDip, nameof(measurements));
            RequireWidth(item.MaxContentWidthDip, nameof(measurements));
            RequireWidth(item.LeftInsetDip, nameof(measurements));
            RequireWidth(item.RightInsetDip, nameof(measurements));
            if (item.MinContentWidthDip > item.MaxContentWidthDip)
                throw new ArgumentException("Minimum content width cannot exceed maximum content width.", nameof(measurements));
            if (!result.TryAdd((item.RowIndex, item.CellIndex), item))
                throw new ArgumentException("Each physical cell must be measured only once.", nameof(measurements));
        }
        return result;
    }

    private static double[] MinimumIntrinsicGrid(int columnCount, IReadOnlyList<IntrinsicCellConstraint> constraints)
    {
        var endingAt = constraints.ToLookup(item => item.Start + item.Span);
        var prefix = new double[columnCount + 1];
        for (var end = 1; end <= columnCount; end++)
        {
            prefix[end] = prefix[end - 1];
            foreach (var item in endingAt[end])
                prefix[end] = Math.Max(prefix[end], AddIntrinsicWidths(prefix[item.Start], item.Minimum));
        }
        var widths = new double[columnCount];
        for (var column = 0; column < columnCount; column++)
            widths[column] = prefix[column + 1] - prefix[column];
        return widths;
    }

    private static void GrowIntrinsicSpan(double[] widths, IntrinsicCellConstraint constraint, double required)
    {
        var current = SumIntrinsicSpan(widths, constraint.Start, constraint.Span);
        if (required <= current)
            return;
        var widest = constraint.Start;
        for (var column = widest + 1; column < constraint.Start + constraint.Span; column++)
            if (widths[column] > widths[widest])
                widest = column;
        widths[widest] = AddIntrinsicWidths(widths[widest], required - current);
    }

    private static void ShrinkIntrinsicSlack(double[] widths, IReadOnlyList<IntrinsicCellConstraint> constraints, double target)
    {
        // Remove only width that is slack for every containing span. If interacting spans require
        // moving width between columns, the minimum-grid interpolation handles that next. Retain the
        // span totals while shrinking rather than rescanning every span for every grid column.
        var totals = constraints.Select(item => SumIntrinsicSpan(widths, item.Start, item.Span)).ToArray();
        var total = SumIntrinsicWidths(widths);
        for (var column = 0; column < widths.Length; column++)
        {
            var excess = total - target;
            if (excess <= 0)
                return;
            var slack = widths[column];
            for (var index = 0; index < constraints.Count; index++)
            {
                var item = constraints[index];
                if (column >= item.Start && column < item.Start + item.Span)
                    slack = Math.Min(slack, Math.Max(0, totals[index] - item.Minimum));
            }
            var reduction = Math.Min(excess, slack);
            widths[column] -= reduction;
            total -= reduction;
            if (reduction > 0)
                for (var index = 0; index < constraints.Count; index++)
                {
                    var item = constraints[index];
                    if (column >= item.Start && column < item.Start + item.Span)
                        totals[index] -= reduction;
                }
        }
    }

    private static double SumIntrinsicSpan(double[] widths, int start, int span) =>
        SumIntrinsicWidths(widths.Skip(start).Take(span));

    private static void ScaleIntrinsicWidths(double[] widths, double target)
    {
        var total = SumIntrinsicWidths(widths);
        if (total <= 0)
            return;
        for (var column = 0; column < widths.Length; column++)
            widths[column] = (widths[column] / total) * target;
    }

    private static double SumIntrinsicWidths(IEnumerable<double> widths)
    {
        var result = 0d;
        foreach (var width in widths)
            result = AddIntrinsicWidths(result, width);
        return result;
    }

    private static double AddIntrinsicWidths(double first, double second)
    {
        var result = first + second;
        RequireWidth(result, "measurements");
        return result;
    }

    private static double PointsToIntrinsicDip(double points, string parameter)
    {
        RequireWidth(points, parameter);
        var dip = PageLayout.PointsToDip(points);
        RequireWidth(dip, parameter);
        return dip;
    }

    private static void RequireWidth(double width, string parameter)
    {
        if (!double.IsFinite(width) || width < 0)
            throw new ArgumentOutOfRangeException(parameter, "Widths must be finite and nonnegative.");
    }
}
