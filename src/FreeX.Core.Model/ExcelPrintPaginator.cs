namespace FreeX.Core.Model;

/// <summary>
/// Result of <see cref="ExcelPrintPaginator.Paginate"/>: the first row/column of every page after the
/// first (automatic breaks merged with the sheet's manual breaks, exactly what Excel reports through
/// <c>HPageBreaks</c>/<c>VPageBreaks</c>), plus the zoom percentage the pagination was computed at.
/// </summary>
public sealed record ExcelPrintPaginationResult(
    IReadOnlyList<uint> RowBreaks,
    IReadOnlyList<uint> ColumnBreaks,
    int ZoomPercent);

/// <summary>
/// Excel-calibrated print pagination. The rule was measured against real Excel (HPageBreaks /
/// VPageBreaks and PDF page counts, independent of the installed printer) and is the single source of
/// truth for the preview, print and export paths.
///
/// <para>
/// Excel lays the sheet out on a 600-unit-per-inch grid. A row or column of N points occupies
/// <c>round(N * 600 / 72 * k)</c> units, where the stretch factor <c>k</c> is slightly above 1
/// (<see cref="RowStretch"/> on the vertical axis, <see cref="ColumnStretch"/> on the horizontal axis),
/// which is why a Letter page holds about 44 default rows instead of the 45-47 that an exact
/// points-to-inches fit would give. At a zoom of Z percent every item shrinks to
/// <c>floor(units * Z / 100 + 0.5)</c> units. The page body is the paper size minus the left/right (or
/// top/bottom) margin in units, less a small fixed slack (<see cref="RowSlackUnits"/> /
/// <see cref="ColumnSlackUnits"/>). Header and footer margins and text never change pagination: Excel
/// lets a header overlap the body instead of pushing it.
/// </para>
///
/// <para>
/// Pages are filled greedily item by item; a manual break (or an item that would overflow) starts a new
/// page, and the print-title rows/columns are charged against the budget of every page after the one
/// they first appear on. Fit-to-pages picks the largest whole zoom (never above 100) whose break count
/// satisfies the requested number of pages.
/// </para>
/// </summary>
public static class ExcelPrintPaginator
{
    /// <summary>Layout grid resolution Excel paginates on, in units per inch.</summary>
    public const double UnitsPerInch = 600.0;

    /// <summary>Vertical stretch applied to a row height (points) before it is laid out.</summary>
    public const double RowStretch = 1.0495;

    /// <summary>Horizontal stretch applied to a column width (points) before it is laid out.</summary>
    public const double ColumnStretch = 1.025;

    /// <summary>Fixed vertical slack, in layout units, removed from the printable body height.</summary>
    public const int RowSlackUnits = 8;

    /// <summary>Fixed horizontal slack, in layout units, removed from the printable body width.</summary>
    public const int ColumnSlackUnits = 14;

    public const int MinimumZoomPercent = 10;
    public const int MaximumZoomPercent = 400;

    private const double PointsPerPixel = 0.75;
    private const double UnitsPerPoint = UnitsPerInch / 72.0;

    /// <summary>Layout units occupied at 100% zoom by a row of <paramref name="heightPixels"/> (96 dpi) pixels.</summary>
    public static long RowUnits(double heightPixels) =>
        heightPixels <= 0 ? 0 : Math.Max(1, RoundHalfUp(heightPixels * PointsPerPixel * UnitsPerPoint * RowStretch));

    /// <summary>Layout units occupied at 100% zoom by a column of <paramref name="widthPixels"/> (96 dpi) pixels.</summary>
    public static long ColumnUnits(double widthPixels) =>
        widthPixels <= 0 ? 0 : Math.Max(1, RoundHalfUp(widthPixels * PointsPerPixel * UnitsPerPoint * ColumnStretch));

    /// <summary>Printable body height in layout units for a page of the given printable height in inches.</summary>
    public static long BodyHeightUnits(double printableHeightInches) =>
        Math.Max(1, (long)Math.Floor(printableHeightInches * UnitsPerInch) - RowSlackUnits);

    /// <summary>Printable body width in layout units for a page of the given printable width in inches.</summary>
    public static long BodyWidthUnits(double printableWidthInches) =>
        Math.Max(1, (long)Math.Floor(printableWidthInches * UnitsPerInch) - ColumnSlackUnits);

    /// <summary>Size of an item after the zoom has been applied (Excel rounds half up).</summary>
    public static long ScaledUnits(long units, int zoomPercent) =>
        zoomPercent == 100 ? units : (units * zoomPercent + 50) / 100;

    public static ExcelPrintPaginationResult Paginate(
        GridRange printRange,
        WorksheetScaleToFit scaleToFit,
        WorksheetRepeatRange? printTitleRows,
        WorksheetRepeatRange? printTitleColumns,
        double printableWidthInches,
        double printableHeightInches,
        Func<uint, double> rowHeightPixels,
        Func<uint, double> columnWidthPixels,
        IReadOnlyCollection<uint>? rowPageBreaks = null,
        IReadOnlyCollection<uint>? columnPageBreaks = null,
        Func<uint, bool>? isRowHidden = null,
        Func<uint, bool>? isColumnHidden = null)
    {
        ArgumentNullException.ThrowIfNull(rowHeightPixels);
        ArgumentNullException.ThrowIfNull(columnWidthPixels);

        var rows = new Axis(
            printRange.Start.Row,
            printRange.End.Row,
            printTitleRows,
            CellAddress.MaxRow,
            BodyHeightUnits(printableHeightInches),
            rowHeightPixels,
            RowUnits,
            isRowHidden,
            rowPageBreaks);
        var columns = new Axis(
            printRange.Start.Col,
            printRange.End.Col,
            printTitleColumns,
            CellAddress.MaxCol,
            BodyWidthUnits(printableWidthInches),
            columnWidthPixels,
            ColumnUnits,
            isColumnHidden,
            columnPageBreaks);

        var zoom = ResolveZoom(scaleToFit, rows, columns);
        return new ExcelPrintPaginationResult(rows.Breaks(zoom), columns.Breaks(zoom), zoom);
    }

    private static int ResolveZoom(WorksheetScaleToFit scaleToFit, Axis rows, Axis columns)
    {
        if (scaleToFit.ScalePercent is { } percent)
            return Math.Clamp(percent, MinimumZoomPercent, MaximumZoomPercent);

        var wide = scaleToFit.FitToPagesWide is >= 1 ? scaleToFit.FitToPagesWide : null;
        var tall = scaleToFit.FitToPagesTall is >= 1 ? scaleToFit.FitToPagesTall : null;
        if (wide is null && tall is null)
            return 100;

        bool Fits(int zoom) =>
            (wide is null || columns.Breaks(zoom).Count + 1 <= wide) &&
            (tall is null || rows.Breaks(zoom).Count + 1 <= tall);

        if (Fits(100))
            return 100;

        // Fit-to-pages only ever shrinks. Page count is non-increasing as the zoom drops, so the
        // largest fitting zoom is found by bisection.
        if (!Fits(MinimumZoomPercent))
            return MinimumZoomPercent;

        int low = MinimumZoomPercent, high = 100;
        while (high - low > 1)
        {
            var mid = (low + high) / 2;
            if (Fits(mid))
                low = mid;
            else
                high = mid;
        }

        return low;
    }

    private static long RoundHalfUp(double value) => (long)Math.Floor(value + 0.5);

    private sealed class Axis
    {
        private readonly uint _first;
        private readonly uint _last;
        private readonly WorksheetRepeatRange? _title;
        private readonly long _capacity;
        private readonly IReadOnlyCollection<uint>? _manualBreaks;
        private readonly Dictionary<int, IReadOnlyList<uint>> _cache = [];
        private readonly uint[] _items;
        private readonly long[] _units;
        private readonly long[] _titleItemUnits = [];

        public Axis(
            uint first,
            uint last,
            WorksheetRepeatRange? title,
            uint maxItem,
            long capacity,
            Func<uint, double> sizePixels,
            Func<double, long> toUnits,
            Func<uint, bool>? isHidden,
            IReadOnlyCollection<uint>? manualBreaks)
        {
            _first = first;
            _last = last;
            _title = title is { } range && range.Start >= 1 && range.Start <= maxItem && range.End >= range.Start
                ? new WorksheetRepeatRange(range.Start, Math.Min(range.End, maxItem))
                : null;
            _capacity = capacity;
            _manualBreaks = manualBreaks;

            var items = new List<uint>();
            var units = new List<long>();
            if (last >= first)
            {
                for (var item = first; item <= last; item++)
                {
                    if (isHidden?.Invoke(item) == true)
                        continue;

                    items.Add(item);
                    units.Add(toUnits(sizePixels(item)));
                    if (item == uint.MaxValue)
                        break;
                }
            }

            _items = [.. items];
            _units = [.. units];
            if (_title is { } t)
            {
                // Title items are charged against every page that starts after them, wherever the
                // print range itself begins.
                var titleUnits = new List<long>();
                for (var item = t.Start; item <= t.End; item++)
                {
                    if (isHidden?.Invoke(item) != true)
                        titleUnits.Add(toUnits(sizePixels(item)));
                }

                _titleItemUnits = [.. titleUnits];
            }
        }

        public IReadOnlyList<uint> Breaks(int zoom)
        {
            if (_cache.TryGetValue(zoom, out var cached))
                return cached;

            var manual = _manualBreaks is { Count: > 0 } ? new HashSet<uint>(_manualBreaks) : null;

            long titleUnits = 0;
            foreach (var units in _titleItemUnits)
                titleUnits += ScaledUnits(units, zoom);

            var breaks = new List<uint>();
            long used = 0;
            var pageHasItem = false;
            for (var i = 0; i < _items.Length; i++)
            {
                var item = _items[i];
                var size = ScaledUnits(_units[i], zoom);
                var startsPage = pageHasItem &&
                    ((manual is not null && manual.Contains(item)) || used + size > _capacity);
                if (startsPage)
                {
                    breaks.Add(item);
                    used = _title is { } t && t.End < item ? titleUnits : 0;
                    pageHasItem = false;
                }

                used += size;
                pageHasItem = true;
            }

            _cache[zoom] = breaks;
            return breaks;
        }
    }
}
