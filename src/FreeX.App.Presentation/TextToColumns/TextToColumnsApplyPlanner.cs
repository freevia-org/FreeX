using System.Globalization;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.TextToColumns;

public sealed record TextToColumnsSheetApplyPlan(
    SheetId SheetId,
    GridRange SourceRange,
    CellAddress Destination,
    IReadOnlyList<(CellAddress Address, Cell NewCell)> Edits,
    bool ExceedsWorksheetBounds = false);

/// <summary>
/// Parses a field the way typing it into a cell would: the value and the number format Excel picks
/// from its shape ("50%" gets 0%, "$1" a currency format, "1:30" h:mm, "Jan 5" d-mmm), or null for
/// General. Supplied by the app layer, which owns typed-entry parsing.
/// </summary>
public delegate ScalarValue TextToColumnsTypedEntryParser(string text, out string? inferredNumberFormat);

public static class TextToColumnsApplyPlanner
{
    public const string OutsideBoundsMessage = "The Text to Columns result falls outside the worksheet bounds.";

    /// <summary>Reads display values through the last populated row, retaining interior blanks.</summary>
    public static IReadOnlyList<string> ReadSourceTexts(Sheet sheet, GridRange range, bool uses1904DateSystem = false)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        var texts = new List<string>();
        var lastRow = LastContentRow(sheet, range);
        for (var row = range.Start.Row; row <= lastRow; row++)
            texts.Add(FormatSourceValue(sheet.GetValue(row, range.Start.Col), uses1904DateSystem));

        while (texts.Count > 0 && string.IsNullOrEmpty(texts[^1]))
            texts.RemoveAt(texts.Count - 1);
        return texts;
    }

    private static string FormatSourceValue(ScalarValue value, bool uses1904DateSystem)
    {
        if (value is DateTimeValue date)
        {
            try
            {
                var timeOnly = !uses1904DateSystem && date.Value is >= 0 and < 1;
                var calendar = uses1904DateSystem
                    ? new DateTime(1904, 1, 1).AddDays(date.Value)
                    : timeOnly ? DateTime.MinValue.AddDays(date.Value) : date.ToDateTime();
                // Match the millisecond precision of OADate conversion and avoid displaying
                // floating-point noise from the 1904 epoch conversion as fractional seconds.
                var remainder = calendar.Ticks % TimeSpan.TicksPerMillisecond;
                var adjustment = remainder < TimeSpan.TicksPerMillisecond / 2
                    ? -remainder : TimeSpan.TicksPerMillisecond - remainder;
                if (calendar.Ticks <= DateTime.MaxValue.Ticks - adjustment)
                    calendar = calendar.AddTicks(adjustment);
                var format = timeOnly ? "HH:mm:ss.FFFFFFF" :
                    calendar.TimeOfDay == TimeSpan.Zero ? "yyyy-MM-dd" : "yyyy-MM-dd HH:mm:ss.FFFFFFF";
                return calendar.ToString(format, CultureInfo.InvariantCulture);
            }
            catch (Exception error) when (error is ArgumentException or OverflowException)
            {
                return date.Value.ToString(CultureInfo.InvariantCulture);
            }
        }

        return SpreadsheetDisplayFormatter.FormatScalarValue(value);
    }

    private static uint LastContentRow(Sheet sheet, GridRange range) =>
        sheet.GetContentUsedRange() is { } used
            ? Math.Min(range.End.Row, used.End.Row)
            : 0;

    public static List<(CellAddress Address, Cell NewCell)> BuildEdits(
        Sheet sheet,
        GridRange range,
        char delimiter) =>
        BuildEdits(sheet, range, delimiter.ToString());

    public static List<(CellAddress Address, Cell NewCell)> BuildEdits(
        Sheet sheet,
        GridRange range,
        CellAddress destination,
        char delimiter,
        IReadOnlyList<TextToColumnsColumnFormat>? columnFormats = null,
        TextToColumnsAdvancedOptions? advancedOptions = null) =>
        BuildEdits(sheet, range, destination, delimiter.ToString(), columnFormats, advancedOptions);

    public static List<(CellAddress Address, Cell NewCell)> BuildEdits(
        Sheet sheet,
        GridRange range,
        string delimiters) =>
        BuildEdits(sheet, range, range.Start, null, null, text => SplitText(text, delimiters));

    public static List<(CellAddress Address, Cell NewCell)> BuildEdits(
        Sheet sheet,
        GridRange range,
        CellAddress destination,
        string delimiters,
        IReadOnlyList<TextToColumnsColumnFormat>? columnFormats = null,
        TextToColumnsAdvancedOptions? advancedOptions = null) =>
        BuildEdits(sheet, range, destination, columnFormats, advancedOptions, text => SplitText(text, delimiters));

    public static List<(CellAddress Address, Cell NewCell)> BuildEdits(
        Sheet sheet,
        GridRange range,
        string delimiters,
        char? textQualifier,
        bool treatConsecutiveDelimitersAsOne) =>
        BuildEdits(
            sheet,
            range,
            range.Start,
            null,
            null,
            text => SplitText(text, delimiters, textQualifier, treatConsecutiveDelimitersAsOne));

    public static List<(CellAddress Address, Cell NewCell)> BuildEdits(
        Sheet sheet,
        GridRange range,
        CellAddress destination,
        string delimiters,
        char? textQualifier,
        bool treatConsecutiveDelimitersAsOne,
        IReadOnlyList<TextToColumnsColumnFormat>? columnFormats = null,
        TextToColumnsAdvancedOptions? advancedOptions = null) =>
        BuildEdits(
            sheet,
            range,
            destination,
            columnFormats,
            advancedOptions,
            text => SplitText(text, delimiters, textQualifier, treatConsecutiveDelimitersAsOne));

    public static List<(CellAddress Address, Cell NewCell)> BuildFixedWidthEdits(
        Sheet sheet,
        GridRange range,
        IReadOnlyList<int> breakPositions) =>
        BuildEdits(sheet, range, range.Start, null, null, text => SplitFixedWidthText(text, breakPositions), keepTextSpaces: false);

    public static List<(CellAddress Address, Cell NewCell)> BuildFixedWidthEdits(
        Sheet sheet,
        GridRange range,
        CellAddress destination,
        IReadOnlyList<int> breakPositions,
        IReadOnlyList<TextToColumnsColumnFormat>? columnFormats = null,
        TextToColumnsAdvancedOptions? advancedOptions = null) =>
        BuildEdits(sheet, range, destination, columnFormats, advancedOptions, text => SplitFixedWidthText(text, breakPositions), keepTextSpaces: false);

    public static IReadOnlyList<TextToColumnsSheetApplyPlan> BuildSheetPlans(
        Workbook workbook,
        IReadOnlyList<SheetId> targetSheetIds,
        GridRange sourceRange,
        TextToColumnsDialogResult result,
        TextToColumnsTypedEntryParser? typedEntryParser = null)
    {
        ArgumentNullException.ThrowIfNull(workbook);
        ArgumentNullException.ThrowIfNull(targetSheetIds);
        ArgumentNullException.ThrowIfNull(result);

        return targetSheetIds
            .Distinct()
            .Select(sheetId => BuildSheetPlan(workbook, workbook.GetSheet(sheetId), sourceRange, result, typedEntryParser))
            .Where(plan => plan is not null)
            .Cast<TextToColumnsSheetApplyPlan>()
            .ToList();
    }

    public static IReadOnlyList<CellAddress> FindOverwriteTargets(
        Workbook workbook,
        IReadOnlyList<SheetId> targetSheetIds,
        GridRange sourceRange,
        TextToColumnsDialogResult result)
    {
        var targets = new List<CellAddress>();
        foreach (var plan in BuildSheetPlans(workbook, targetSheetIds, sourceRange, result))
        {
            var sheet = workbook.GetSheet(plan.SheetId);
            if (sheet is null)
                continue;

            targets.AddRange(FindOverwriteTargets(sheet, plan.Edits, plan.SourceRange, plan.Destination));
        }

        return targets;
    }

    public static IReadOnlyList<(CellAddress Address, Cell NewCell)> MapResultToEdits(
        SheetId sheetId,
        TextToColumnsResult result,
        GridRange sourceRange,
        CellAddress? destination = null,
        TextToColumnsAdvancedOptions? advancedOptions = null,
        bool uses1904DateSystem = false)
    {
        ArgumentNullException.ThrowIfNull(result);

        var edits = new List<(CellAddress Address, Cell NewCell)>();
        var start = destination ?? sourceRange.Start;
        for (var rowIndex = 0; rowIndex < result.Rows.Count; rowIndex++)
        {
            AddFieldEdits(
                edits,
                sheetId,
                start.Row + (uint)rowIndex,
                start.Col,
                result.Rows[rowIndex].Fields,
                result.ColumnCount,
                result.ColumnFormats,
                advancedOptions,
                fillMissingFields: false,
                trimFields: true,
                uses1904DateSystem: uses1904DateSystem);
        }

        return edits;
    }

    public static IReadOnlyList<CellAddress> FindOverwriteTargets(
        Sheet sheet,
        IEnumerable<(CellAddress Address, Cell NewCell)> edits,
        GridRange sourceRange,
        CellAddress? destination = null)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentNullException.ThrowIfNull(edits);

        var conflicts = new List<CellAddress>();
        var seen = new HashSet<CellAddress>();
        // Source cells are expected replacements only for an in-place split.
        // A shifted destination can overwrite a different source row.
        var inPlace = destination is null || destination.Value == sourceRange.Start;
        foreach (var (address, _) in edits)
        {
            if (!seen.Add(address) ||
                (inPlace && IsOriginalSourceCell(address, sourceRange)) ||
                (sheet.GetCell(address)?.HasFormula != true && sheet.GetValue(address) is BlankValue))
            {
                continue;
            }

            conflicts.Add(address);
        }

        return conflicts;
    }

    public static string[] SplitText(string text, string delimiters) =>
        TextToColumnsSplitter.SplitDelimited(text, delimiters);

    public static string[] SplitText(
        string text,
        string delimiters,
        char? textQualifier,
        bool treatConsecutiveDelimitersAsOne) =>
        TextToColumnsSplitter.SplitDelimited(text, delimiters, textQualifier, treatConsecutiveDelimitersAsOne);

    public static string[] SplitFixedWidthText(string text, IReadOnlyList<int> breakPositions) =>
        TextToColumnsSplitter.SplitFixedWidth(text, breakPositions);

    private static TextToColumnsSheetApplyPlan? BuildSheetPlan(
        Workbook workbook,
        Sheet? sheet,
        GridRange sourceRange,
        TextToColumnsDialogResult result,
        TextToColumnsTypedEntryParser? typedEntryParser)
    {
        if (sheet is null)
            return null;

        var uses1904DateSystem = workbook.Uses1904DateSystem;
        var inferredFormats = typedEntryParser is null ? null : new Dictionary<CellAddress, string>();

        var sheetRange = GroupedSheetRangePlanner.RemapRangeToSheet(sourceRange, sheet.Id);
        var destination = RemapDestination(result.Destination ?? sourceRange.Start, sheet.Id);
        var exceedsBounds = false;
        var fixedWidth = result.SplitMode == TextToColumnsSplitMode.FixedWidth;
        var edits = BuildEdits(sheet, sheetRange, destination, result.ColumnFormats, result.AdvancedOptions,
            fixedWidth
                ? text => SplitFixedWidthText(text, result.FixedWidthBreakPositions ?? [])
                : text => SplitText(text, result.Delimiters, result.TextQualifierChar, result.TreatConsecutiveDelimitersAsOne),
            keepTextSpaces: !fixedWidth, onOutsideBounds: () => exceedsBounds = true,
            uses1904DateSystem: uses1904DateSystem,
            typedEntryParser: typedEntryParser,
            inferredFormats: inferredFormats);

        if (inferredFormats is { Count: > 0 })
            ApplyInferredNumberFormats(workbook, sheet, edits, inferredFormats);

        return new TextToColumnsSheetApplyPlan(sheet.Id, sheetRange, destination, edits, exceedsBounds);
    }

    /// <summary>
    /// Excel gives a converted field the number format typing it would (COM-verified: "50%" shows as
    /// 50% with 0%, "$1" with a currency format, "1e3" as 1.00E+03, "3:30 PM" with h:mm AM/PM), but
    /// only where the destination cell's format is General; a formatted destination keeps its format.
    /// </summary>
    private static void ApplyInferredNumberFormats(
        Workbook workbook,
        Sheet sheet,
        List<(CellAddress Address, Cell NewCell)> edits,
        Dictionary<CellAddress, string> inferredFormats)
    {
        for (var index = 0; index < edits.Count; index++)
        {
            var (address, newCell) = edits[index];
            if (!inferredFormats.TryGetValue(address, out var numberFormat))
                continue;

            var existingStyleId = sheet.GetCell(address)?.StyleId ?? sheet.GetStyleOnly(address.Row, address.Col) ?? StyleId.Default;
            var existingStyle = workbook.GetStyle(existingStyleId);
            if (!string.IsNullOrEmpty(existingStyle.NumberFormat) &&
                !existingStyle.NumberFormat.Equals("General", StringComparison.OrdinalIgnoreCase))
                continue;

            var style = existingStyle.Clone();
            style.NumberFormat = numberFormat;
            newCell.StyleId = workbook.RegisterStyle(style);
        }
    }

    private static CellAddress RemapDestination(CellAddress destination, SheetId sheetId) =>
        new(sheetId, destination.Row, destination.Col);

    private static List<(CellAddress Address, Cell NewCell)> BuildEdits(
        Sheet sheet,
        GridRange range,
        CellAddress destination,
        IReadOnlyList<TextToColumnsColumnFormat>? columnFormats,
        TextToColumnsAdvancedOptions? advancedOptions,
        Func<string, string[]> split,
        bool keepTextSpaces = true,
        Action? onOutsideBounds = null,
        bool uses1904DateSystem = false,
        TextToColumnsTypedEntryParser? typedEntryParser = null,
        Dictionary<CellAddress, string>? inferredFormats = null)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentNullException.ThrowIfNull(split);

        var edits = new List<(CellAddress Address, Cell NewCell)>();
        var lastRow = LastContentRow(sheet, range);
        for (var row = range.Start.Row; row <= lastRow; row++)
        {
            var sourceAddress = new CellAddress(sheet.Id, row, range.Start.Col);
            var cellValue = sheet.GetValue(sourceAddress);
            if (cellValue is BlankValue)
                continue;

            var targetRow = destination.Row + (row - range.Start.Row);

            string text;
            if (cellValue is TextValue textValue)
            {
                text = textValue.Value;
            }
            else if (new CellAddress(sheet.Id, targetRow, destination.Col) == sourceAddress)
            {
                // Destination is the source cell itself: leaving a non-text value untouched
                // is equivalent to rewriting it, so skip it exactly as before rather than churn it.
                continue;
            }
            else
            {
                // Destination differs from the source cell: a non-text row (e.g. a genuine
                // Number/DateTime/Bool typed directly into the cell) must still carry its value
                // across, or the destination row is silently left blank. Mirrors the Avalonia
                // shell's ReadTextToColumnsSources, which stringifies every scalar type up front.
                text = FormatSourceValue(cellValue, uses1904DateSystem);
            }

            var parts = split(text);
            // An unsplit date in a General column already has the correct workbook serial.
            // Retain it directly so formatting and reparsing cannot lose time precision.
            if (cellValue is DateTimeValue && parts.Length == 1 && parts[0] == text &&
                GetColumnFormat(columnFormats, 0) == TextToColumnsColumnFormat.General)
            {
                edits.Add((new CellAddress(sheet.Id, targetRow, destination.Col), Cell.FromValue(cellValue)));
                continue;
            }

            AddFieldEdits(
                edits,
                sheet.Id,
                targetRow,
                destination.Col,
                parts,
                parts.Length,
                columnFormats,
                advancedOptions,
                fillMissingFields: false,
                trimFields: true,
                keepTextSpaces: keepTextSpaces,
                onOutsideBounds: onOutsideBounds,
                uses1904DateSystem: uses1904DateSystem,
                typedEntryParser: typedEntryParser,
                inferredFormats: inferredFormats);
        }

        return edits;
    }

    private static void AddFieldEdits(
        List<(CellAddress Address, Cell NewCell)> edits,
        SheetId sheetId,
        uint targetRow,
        uint startCol,
        IReadOnlyList<string> fields,
        int fieldCount,
        IReadOnlyList<TextToColumnsColumnFormat>? columnFormats,
        TextToColumnsAdvancedOptions? advancedOptions,
        bool fillMissingFields,
        bool trimFields,
        bool keepTextSpaces = true,
        Action? onOutsideBounds = null,
        bool uses1904DateSystem = false,
        TextToColumnsTypedEntryParser? typedEntryParser = null,
        Dictionary<CellAddress, string>? inferredFormats = null)
    {
        var outputIndex = 0u;
        for (var index = 0; index < fieldCount; index++)
        {
            var columnFormat = GetColumnFormat(columnFormats, index);
            if (columnFormat == TextToColumnsColumnFormat.Skip)
                continue;

            var targetCol = startCol + outputIndex;
            if (targetRow > CellAddress.MaxRow || targetCol > CellAddress.MaxCol)
            {
                onOutsideBounds?.Invoke();
                outputIndex++;
                continue;
            }

            if (!fillMissingFields && index >= fields.Count)
                continue;

            var text = index < fields.Count ? fields[index] : string.Empty;
            var address = new CellAddress(sheetId, targetRow, targetCol);
            ScalarValue value;
            if (text.Length == 0)
            {
                // Excel leaves the cell of an empty field empty rather than storing "".
                value = BlankValue.Instance;
            }
            else if (index == 0 && columnFormat == TextToColumnsColumnFormat.General && text.Length > 1 && text.StartsWith("'", StringComparison.Ordinal))
            {
                // A leading apostrophe on the first field is Excel's text marker and is not kept.
                edits.Add((address, Cell.FromValue(new TextValue(text[1..]))));
                outputIndex++;
                continue;
            }
            else if (columnFormat == TextToColumnsColumnFormat.General && text.Length > 1 && text[0] == '=')
            {
                // Like typing it: a field that starts with "=" becomes a formula.
                edits.Add((address, Cell.FromFormula(text[1..])));
                outputIndex++;
                continue;
            }
            else if (trimFields && columnFormat != TextToColumnsColumnFormat.Text)
            {
                // Numbers, dates and the like are recognised on the trimmed text, but a field that
                // stays text keeps its surrounding spaces, exactly as Excel does.
                // Delimited fields that stay text keep their surrounding spaces; fixed-width fields
                // are trimmed (both match Excel).
                value = TextToColumnsValueConverter.ConvertValue(text.Trim(), columnFormat, advancedOptions, uses1904DateSystem);
                if (value is TextValue && keepTextSpaces)
                    value = TextToColumnsValueConverter.ConvertValue(text, columnFormat, advancedOptions, uses1904DateSystem);
            }
            else
            {
                value = TextToColumnsValueConverter.ConvertValue(text, columnFormat, advancedOptions, uses1904DateSystem);
            }

            if (typedEntryParser is not null && columnFormat == TextToColumnsColumnFormat.General && text.Trim().Length > 0)
            {
                var typed = typedEntryParser(text.Trim(), out var numberFormat);
                // An elapsed time past 24 hours ("25:00") is a [h]:mm:ss time in Excel, not text.
                if (value is TextValue && typed is DateTimeValue && numberFormat?.StartsWith("[h]", StringComparison.Ordinal) == true)
                    value = typed;
                if (numberFormat is not null && inferredFormats is not null && SameNumber(value, typed))
                    inferredFormats[address] = numberFormat;
            }

            edits.Add((address, Cell.FromValue(value)));
            outputIndex++;
        }
    }

    private static bool SameNumber(ScalarValue converted, ScalarValue typed)
    {
        static double? Serial(ScalarValue value) => value switch
        {
            NumberValue number => number.Value,
            DateTimeValue dateTime => dateTime.Value,
            _ => null,
        };

        return Serial(converted) is { } left && Serial(typed) is { } right && Math.Abs(left - right) < 1e-9;
    }

    private static TextToColumnsColumnFormat GetColumnFormat(
        IReadOnlyList<TextToColumnsColumnFormat>? columnFormats,
        int index) =>
        columnFormats is not null && index >= 0 && index < columnFormats.Count
            ? columnFormats[index]
            : TextToColumnsColumnFormat.General;

    private static bool IsOriginalSourceCell(CellAddress address, GridRange sourceRange) =>
        address.Sheet == sourceRange.Start.Sheet &&
        address.Col == sourceRange.Start.Col &&
        address.Row >= sourceRange.Start.Row &&
        address.Row <= sourceRange.End.Row;
}
