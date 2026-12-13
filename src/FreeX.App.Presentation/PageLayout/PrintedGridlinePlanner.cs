namespace FreeX.App.Presentation.PageLayout;

/// <summary>
/// One printed gridline run in page-grid index space. A vertical run sits on column boundary
/// <see cref="Line"/> (0 = the grid's left edge) and spans rows [<see cref="From"/>, <see cref="To"/>);
/// a horizontal run sits on row boundary <see cref="Line"/> and spans columns [From, To).
/// </summary>
public readonly record struct PrintedGridlineRun(bool Vertical, int Line, int From, int To);

/// <summary>
/// Plans printed gridlines the way Excel prints them, for both the PDF export and the print
/// preview: no gridline inside a merged area, and no vertical gridline under text that spills
/// across empty neighbors. Each path maps the runs to its own coordinates.
/// </summary>
public static class PrintedGridlinePlanner
{
    /// <summary>
    /// Builds the gridline runs for a page grid of <paramref name="rowCount"/> x
    /// <paramref name="columnCount"/> cells. <paramref name="mergeOf"/> returns a key identifying the
    /// merged area a page cell (row index, column index) belongs to, or null.
    /// <paramref name="hiddenVertical"/> holds (row index, column boundary) pairs that spilled text
    /// covers.
    /// </summary>
    public static IReadOnlyList<PrintedGridlineRun> Plan(
        int rowCount,
        int columnCount,
        Func<int, int, object?> mergeOf,
        IReadOnlySet<(int Row, int Boundary)> hiddenVertical)
    {
        ArgumentNullException.ThrowIfNull(mergeOf);
        ArgumentNullException.ThrowIfNull(hiddenVertical);
        var runs = new List<PrintedGridlineRun>(rowCount + columnCount + 2);

        bool SameMerge(int r1, int c1, int r2, int c2) =>
            mergeOf(r1, c1) is { } first && mergeOf(r2, c2) is { } second && Equals(first, second);

        for (var boundary = 0; boundary <= columnCount; boundary++)
        {
            var inner = boundary > 0 && boundary < columnCount;
            AddRuns(runs, vertical: true, boundary, rowCount, row =>
                inner && (hiddenVertical.Contains((row, boundary)) || SameMerge(row, boundary - 1, row, boundary)));
        }

        for (var boundary = 0; boundary <= rowCount; boundary++)
        {
            var inner = boundary > 0 && boundary < rowCount;
            AddRuns(runs, vertical: false, boundary, columnCount, column =>
                inner && SameMerge(boundary - 1, column, boundary, column));
        }

        return runs;
    }

    /// <summary>
    /// Adds the column boundaries a cell's spilled text covers on its row: every boundary strictly
    /// inside the drawn (and clipped) single-line text extent.
    /// </summary>
    public static void AddSpillBoundaries(
        ISet<(int Row, int Boundary)> hidden,
        int rowIndex,
        PrintedCellTextLayout layout,
        Func<int, double> boundaryX,
        int columnCount)
    {
        ArgumentNullException.ThrowIfNull(hidden);
        ArgumentNullException.ThrowIfNull(layout);
        if (layout.Lines.Count != 1)
            return;
        var line = layout.Lines[0];
        var left = line.X;
        var right = line.X + line.Width;
        if (layout.Clip is { } clip)
        {
            left = Math.Max(left, clip.Left);
            right = Math.Min(right, clip.Right);
        }

        for (var boundary = 1; boundary < columnCount; boundary++)
        {
            var x = boundaryX(boundary);
            if (x > left + 0.5 && x < right - 0.5)
                hidden.Add((rowIndex, boundary));
        }
    }

    private static void AddRuns(
        List<PrintedGridlineRun> runs,
        bool vertical,
        int line,
        int count,
        Func<int, bool> isHidden)
    {
        var start = -1;
        for (var index = 0; index <= count; index++)
        {
            var visible = index < count && !isHidden(index);
            if (visible && start < 0)
                start = index;
            else if (!visible && start >= 0)
            {
                runs.Add(new PrintedGridlineRun(vertical, line, start, index));
                start = -1;
            }
        }
    }
}
