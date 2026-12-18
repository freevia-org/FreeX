using FreeX.Core.Model;

namespace FreeX.App.Presentation.Sparklines;

/// <summary>
/// Pure, UI-free reader that turns each <see cref="SparklineModel"/>'s data range into the numeric
/// series the layout engine draws. Shared by every shell (Windows host and cross-platform port) so
/// the sheet -&gt; series step is single-sourced: data ranges over the supported cell cap are reported
/// as empty, hidden rows and columns are skipped, and only number / date / bool cells contribute.
/// </summary>
public static class SparklineSeriesReader
{
    /// <summary>
    /// Reads every sparkline on <paramref name="sheet"/> into its numeric series, keyed by id.
    /// Data ranges over the supported cell cap are reported as empty. <paramref name="workbook"/> is
    /// used to resolve each sparkline's <see cref="SparklineModel.DataRange"/> to its own source
    /// sheet (Excel allows a sparkline hosted on one sheet to read its data from another), so it
    /// must be the workbook that owns <paramref name="sheet"/>.
    /// </summary>
    public static IReadOnlyDictionary<Guid, IReadOnlyList<double>> BuildValues(Workbook workbook, Sheet sheet)
    {
        ArgumentNullException.ThrowIfNull(workbook);
        ArgumentNullException.ThrowIfNull(sheet);

        var values = new Dictionary<Guid, IReadOnlyList<double>>();
        foreach (var sparkline in sheet.Sparklines)
            values[sparkline.Id] = ReadSeries(workbook, sheet, sparkline);

        return values;
    }

    /// <summary>
    /// Reads each sparkline's optional date-axis range into numeric X positions, keyed by id.
    /// Entries retain blank slots and honor the sparkline's hidden-row/column setting so the
    /// positions line up with <see cref="BuildValues"/>. A missing, unsupported, or differently
    /// shaped axis range is left empty; the layout engine then uses its normal even spacing.
    /// </summary>
    public static IReadOnlyDictionary<Guid, IReadOnlyList<double>> BuildDateAxisPositions(Workbook workbook, Sheet sheet)
    {
        ArgumentNullException.ThrowIfNull(workbook);
        ArgumentNullException.ThrowIfNull(sheet);

        var positions = new Dictionary<Guid, IReadOnlyList<double>>();
        foreach (var sparkline in sheet.Sparklines)
            positions[sparkline.Id] = ReadDateAxisPositions(workbook, sheet, sparkline);

        return positions;
    }

    /// <summary>Reads the configured category/date range for one sparkline.</summary>
    public static IReadOnlyList<double> ReadDateAxisPositions(Workbook workbook, Sheet sheet, SparklineModel sparkline)
    {
        ArgumentNullException.ThrowIfNull(workbook);
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentNullException.ThrowIfNull(sparkline);

        if (sparkline.DateAxisRange is not { } range || !SparklineRangeLimits.IsSupportedDataRange(range))
            return [];

        var dataSheet = workbook.GetSheet(range.Start.Sheet) ?? sheet;
        var positions = new List<double>();
        for (var row = range.Start.Row; row <= range.End.Row; row++)
        {
            if (!sparkline.DisplayHidden && dataSheet.IsRowEffectivelyHidden(row))
                continue;

            for (var col = range.Start.Col; col <= range.End.Col; col++)
            {
                if (!sparkline.DisplayHidden && dataSheet.IsColEffectivelyHidden(col))
                    continue;

                positions.Add(dataSheet.GetValue(row, col) switch
                {
                    NumberValue number => number.Value,
                    DateTimeValue date => date.Value,
                    _ => double.NaN,
                });
            }
        }

        return positions;
    }

    /// <summary>
    /// Reads a single sparkline's data range into its numeric series. Hidden rows and columns are
    /// skipped unless <see cref="SparklineModel.DisplayHidden"/> is set (Excel's "Show data in
    /// hidden rows and columns"), in which case hidden cells contribute to the series like any
    /// other; non-numeric (text) cells are always treated as blank. Blank cells are handled per
    /// <see cref="SparklineModel.DisplayEmptyCellsAs"/>, and every mode keeps the cell's slot/index
    /// in the returned series so downstream x-axis spacing (<see cref="SparklineLayoutEngine"/>'s
    /// <c>i / (values.Count - 1)</c> layout) lines up with Excel regardless of how many blanks
    /// appear: <c>Gap</c> stores <see cref="double.NaN"/> so the layout engine breaks the line at
    /// that slot, <c>Zero</c> stores <c>0</c>, and <c>Span</c> ("Connect data points with line")
    /// stores NaN so the line layout can connect real points without creating synthetic markers.
    /// </summary>
    /// <remarks>
    /// Excel's "Edit Data" dialog lets a sparkline's Data Range live on a different sheet than the
    /// one it is anchored/displayed on (<see cref="SparklineModel.DataRange"/>'s
    /// <c>Start.Sheet</c> vs. <see cref="SparklineModel.Location"/>'s sheet), and
    /// <c>XlsxSparklineMapper</c> round-trips that cross-sheet reference. <paramref name="workbook"/>
    /// resolves the range's own <c>Start.Sheet</c> to the sheet actually holding the source values,
    /// falling back to the host <paramref name="sheet"/> only if that sheet id no longer resolves
    /// (e.g. the source sheet was deleted) -- hidden-row/col checks and cell reads both happen
    /// against that resolved sheet, never unconditionally against the host.
    /// </remarks>
    public static IReadOnlyList<double> ReadSeries(Workbook workbook, Sheet sheet, SparklineModel sparkline)
    {
        ArgumentNullException.ThrowIfNull(workbook);
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentNullException.ThrowIfNull(sparkline);

        if (!SparklineRangeLimits.IsSupportedDataRange(sparkline.DataRange))
            return [];

        var range = sparkline.DataRange;
        var dataSheet = workbook.GetSheet(range.Start.Sheet) ?? sheet;

        var raw = new List<double?>();
        for (var row = range.Start.Row; row <= range.End.Row; row++)
        {
            if (!sparkline.DisplayHidden && dataSheet.IsRowEffectivelyHidden(row))
                continue;

            for (var col = range.Start.Col; col <= range.End.Col; col++)
            {
                if (!sparkline.DisplayHidden && dataSheet.IsColEffectivelyHidden(col))
                    continue;

                raw.Add(dataSheet.GetValue(row, col) switch
                {
                    NumberValue number => number.Value,
                    DateTimeValue date => date.Value,
                    BoolValue boolean => boolean.Value ? 1 : 0,
                    _ => null,
                });
            }
        }

        var series = new List<double>(raw.Count);
        for (var i = 0; i < raw.Count; i++)
        {
            if (raw[i] is { } v)
            {
                series.Add(v);
                continue;
            }

            switch (sparkline.DisplayEmptyCellsAs)
            {
                case SparklineEmptyCellDisplay.Zero:
                    series.Add(0);
                    break;
                case SparklineEmptyCellDisplay.Span:
                    series.Add(double.NaN);
                    break;
                case SparklineEmptyCellDisplay.Gap:
                default:
                    series.Add(double.NaN);
                    break;
            }
        }

        return series;
    }

}
