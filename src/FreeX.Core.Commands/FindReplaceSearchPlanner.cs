using System.Globalization;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Commands;

internal static class FindReplaceSearchPlanner
{
    public readonly record struct SearchText(
        CellAddress Address,
        string Text,
        FindResultTarget Target = FindResultTarget.Cell,
        int? ReplyIndex = null);

    public static IEnumerable<Sheet> SheetsForScope(Workbook workbook, FindOptions options)
    {
        if (options.Within == FindWithin.Sheet && options.CurrentSheetId is { } sheetId)
        {
            var sheet = workbook.GetSheet(sheetId);
            if (sheet is not null)
                yield return sheet;
            yield break;
        }

        foreach (var sheet in workbook.Sheets)
            yield return sheet;
    }

    /// <summary>
    /// What Excel's "Look in: Formulas" sees for a percent-formatted constant: the text as entered
    /// ("50%"), not the stored fraction (0.5). Null when the cell is not such a constant.
    /// </summary>
    internal static string? PercentEntryText(Cell cell, Workbook workbook)
    {
        if (cell.HasFormula || cell.Value is not NumberValue number)
            return null;
        var format = workbook.GetStyle(cell.StyleId).NumberFormat;
        return HasSinglePercentSection(format)
            ? Math.Round(number.Value * 100d, 12).ToString(CultureInfo.InvariantCulture) + "%"
            : null;
    }

    // Excel's Find in Formulas uses percentage entry text when any format section has
    // exactly one operative percent sign. Quoted and escaped characters, and the
    // characters consumed by spacing (_) or fill (*) directives, are literals.
    private static bool HasSinglePercentSection(string format)
    {
        var quoted = false;
        var percentCount = 0;
        for (var i = 0; i < format.Length; i++)
        {
            var ch = format[i];
            if (ch == '"')
            {
                quoted = !quoted;
            }
            else if (!quoted && ch is '\\' or '_' or '*')
            {
                i++;
            }
            else if (!quoted && ch == ';')
            {
                if (percentCount == 1)
                    return true;
                percentCount = 0;
            }
            else if (!quoted && ch == '%')
            {
                percentCount++;
            }
        }

        return percentCount == 1;
    }

    /// <summary>
    /// Excel's "Look in: Formulas" matches a date/time-formatted number against its formula-bar text, which is
    /// the date in the locale short form ("3/15/2023", with a time part when present) rather than the stored
    /// serial number. Measured through COM (Range.Find, xlFormulas).
    /// </summary>
    internal static string? DateEntryText(Cell cell, Workbook workbook)
    {
        if (cell.HasFormula)
            return null;
        NumberValue number;
        if (cell.Value is DateTimeValue dateTime)
        {
            // A typed date or time (stored as a DateTimeValue) shows in the formula bar the same
            // way, whatever its number format.
            number = new NumberValue(dateTime.Value);
        }
        else
        {
            if (cell.Value is not NumberValue numberValue)
                return null;
            var format = workbook.GetStyle(cell.StyleId).NumberFormat;
            if (string.IsNullOrEmpty(format) || !FreeX.Core.Formula.NumberFormatter.IsDateTimeNumberFormat(format))
                return null;
            number = numberValue;
        }

        var value = number.Value;
        var hasTime = Math.Abs(value - Math.Floor(value)) > 1e-9;
        // Excel's formula bar shows the system's short date and long time ("1/2/2024 2:30:00 PM"
        // in the US, "02/01/2024 14:30:00" in the UK).
        if (FreeX.Core.Formula.ExcelDateSystem.TrySerialToDate(value, workbook.Uses1904DateSystem, out var serialDate))
        {
            // Round to the second, as the formula bar does: 14:30 is stored as 0.6041666..., which
            // converts to 14:29:59.999.
            serialDate = new DateTime((serialDate.Ticks + TimeSpan.TicksPerSecond / 2) / TimeSpan.TicksPerSecond * TimeSpan.TicksPerSecond);
            var culture = CultureInfo.CurrentCulture;
            var date = serialDate.ToString(culture.DateTimeFormat.ShortDatePattern, culture);
            var time = serialDate.ToString(culture.DateTimeFormat.LongTimePattern, culture);
            var text = value < 1 ? time : hasTime ? date + " " + time : date;
            // ICU (Linux, macOS) puts a narrow no-break space before AM/PM in en-US; Excel shows a
            // plain space, and replaced text must parse back as a date.
            return text.Replace('\u202F', ' ').Replace('\u00A0', ' ');
        }

        var pattern = value < 1 ? "h:mm:ss AM/PM" : hasTime ? "m/d/yyyy h:mm:ss AM/PM" : "m/d/yyyy";
        return FreeX.Core.Formula.NumberFormatter.Format(number, pattern);
    }

    public static IEnumerable<SearchText> EnumerateSearchTexts(Sheet sheet, FindLookIn lookIn,
        Workbook? workbook = null,
        bool skipNumberValues = false)
    {
        if (lookIn == FindLookIn.Notes)
        {
            foreach (var (address, text) in sheet.Comments)
                yield return new SearchText(address, text, FindResultTarget.Note);
            yield break;
        }

        if (lookIn == FindLookIn.Comments)
        {
            foreach (var (address, comment) in sheet.ThreadedComments)
            {
                yield return new SearchText(address, comment.Text, FindResultTarget.ThreadedComment);

                for (var replyIndex = 0; replyIndex < comment.Replies.Count; replyIndex++)
                    yield return new SearchText(
                        address,
                        comment.Replies[replyIndex].Text,
                        FindResultTarget.ThreadedCommentReply,
                        replyIndex);
            }
            yield break;
        }

        foreach (var (addr, cell) in sheet.EnumerateCells())
        {
            // Excel's "Look in: Values" Find does not return matches in hidden or filtered-out
            // rows/columns ("Values cannot find hidden data"), so Replace All must not rewrite
            // cells a user could never have navigated to via Find Next either. Formulas/Notes/
            // Comments modes are unaffected -- only the Values-mode cell-text branch below is
            // scoped here.
            if (lookIn == FindLookIn.Values &&
                (sheet.IsRowEffectivelyHidden(addr.Row) || sheet.IsColEffectivelyHidden(addr.Col)))
                continue;

            // Performance: skip number cells when the search pattern can never match any
            // invariant numeric rendering (no digits/sign/decimal/exponent or wildcards).
            // This optimisation is only safe when NOT using number-format-aware rendering
            // (formatted numbers can produce arbitrary strings like "50%" or "$1,000.00").
            if (skipNumberValues && cell.Value is NumberValue)
                continue;

            string? text;
            if (lookIn == FindLookIn.Formulas && cell.HasFormula)
            {
                text = cell.FormulaText;
            }
            else if (lookIn == FindLookIn.Formulas && workbook is not null && PercentEntryText(cell, workbook) is { } percentText)
            {
                text = percentText;
            }
            else if (lookIn == FindLookIn.Formulas && workbook is not null && DateEntryText(cell, workbook) is { } dateText)
            {
                text = dateText;
            }
            else if (lookIn == FindLookIn.Values && workbook is not null)
            {
                text = GetDisplayTextFormatted(cell, workbook);
            }
            else
            {
                text = GetDisplayText(cell.Value);
            }

            if (text is not null)
                yield return new SearchText(addr, text);
        }

        // Dynamic-array members live in the spill overlay and have no stored Cell. Values
        // searches must include the values visible in those cells, with their own formatting.
        HashSet<CellAddress>? spillTargets = null;
        if (lookIn == FindLookIn.Values)
        {
            foreach (var address in sheet.EnumerateSpillTargetCells())
            {
                (spillTargets ??= []).Add(address);
                if (sheet.GetCell(address) is not null ||
                    sheet.IsRowEffectivelyHidden(address.Row) || sheet.IsColEffectivelyHidden(address.Col))
                    continue;

                var cell = Cell.FromValue(sheet.GetValue(address));
                var style = sheet.GetStyleOnly(address.Row, address.Col);
                cell.StyleId = style ?? StyleId.Default;
                var text = workbook is null ? GetDisplayText(cell.Value) : GetDisplayTextFormatted(cell, workbook);
                if (text is not null || style is not null)
                    yield return new SearchText(address, text ?? string.Empty);
            }
        }

        // R87-commands-find-replace-5-3: a style-only cell (Sheet.StyleOnly.cs -- an empty cell
        // that was never given a value but carries a fill/font/etc. override) has no Cell entry in
        // _cells, so the loop above never visits it and a blank-"Find what" + Format-criterion
        // search would otherwise silently miss it. Real Excel's format-only Find All does return
        // such cells. Yield it with empty text (matching the cell's actual blank content) so a
        // blank/wildcard search still matches while MatchesRequiredFormat performs the real
        // filtering against the style-only override.
        foreach (var ((row, col), _) in sheet.GetStyleOnlyEntries())
        {
            var addr = new CellAddress(sheet.Id, row, col);

            if (spillTargets?.Contains(addr) == true)
                continue;

            if (lookIn == FindLookIn.Values &&
                (sheet.IsRowEffectivelyHidden(addr.Row) || sheet.IsColEffectivelyHidden(addr.Col)))
                continue;

            yield return new SearchText(addr, string.Empty);
        }
    }

    public static void SortResults(List<FindResult> results, FindSearchOrder searchOrder)
    {
        results.Sort((a, b) =>
        {
            int addressComparison;
            if (searchOrder == FindSearchOrder.ByColumns)
            {
                var colCmp = a.Address.Col.CompareTo(b.Address.Col);
                addressComparison = colCmp != 0 ? colCmp : a.Address.Row.CompareTo(b.Address.Row);
            }
            else
            {
                var rowCmp = a.Address.Row.CompareTo(b.Address.Row);
                addressComparison = rowCmp != 0 ? rowCmp : a.Address.Col.CompareTo(b.Address.Col);
            }

            if (addressComparison != 0)
                return addressComparison;

            var targetComparison = GetTargetSortIndex(a).CompareTo(GetTargetSortIndex(b));
            return targetComparison != 0
                ? targetComparison
                : Nullable.Compare(a.ReplyIndex, b.ReplyIndex);
        });
    }

    private static int GetTargetSortIndex(FindResult result) =>
        result.Target switch
        {
            FindResultTarget.ThreadedComment => 0,
            FindResultTarget.ThreadedCommentReply => 1 + Math.Max(0, result.ReplyIndex ?? 0),
            _ => 0
        };

    public static bool MatchesRequiredFormat(Workbook workbook, Sheet sheet, CellAddress address, StyleDiff? requiredFormat)
    {
        if (requiredFormat is null)
            return true;

        var styleId = sheet.GetEffectiveStyleId(address.Row, address.Col);
        var style = workbook.GetStyle(styleId);

        return Matches(requiredFormat.Bold, style.Bold)
            && Matches(requiredFormat.Italic, style.Italic)
            && Matches(requiredFormat.Underline, style.Underline)
            && Matches(requiredFormat.Strikethrough, style.Strikethrough)
            && Matches(requiredFormat.Superscript, style.Superscript)
            && Matches(requiredFormat.Subscript, style.Subscript)
            && Matches(requiredFormat.FontName, style.FontName)
            && Matches(requiredFormat.FontSize, style.FontSize)
            && Matches(requiredFormat.FontColor, style.FontColor)
            && Matches(requiredFormat.FillColor, style.FillColor)
            && Matches(requiredFormat.FillPatternStyle, style.FillPatternStyle)
            && Matches(requiredFormat.FillPatternColor, style.FillPatternColor)
            && Matches(requiredFormat.HAlign, style.HorizontalAlignment)
            && Matches(requiredFormat.VAlign, style.VerticalAlignment)
            && Matches(requiredFormat.WrapText, style.WrapText)
            && Matches(requiredFormat.ShrinkToFit, style.ShrinkToFit)
            && Matches(requiredFormat.NumberFormat, style.NumberFormat)
            && Matches(requiredFormat.DoubleUnderline, style.DoubleUnderline)
            && Matches(requiredFormat.IndentLevel, style.IndentLevel)
            && Matches(requiredFormat.TextRotation, style.TextRotation)
            && Matches(requiredFormat.BorderTop, style.BorderTop)
            && Matches(requiredFormat.BorderRight, style.BorderRight)
            && Matches(requiredFormat.BorderBottom, style.BorderBottom)
            && Matches(requiredFormat.BorderLeft, style.BorderLeft)
            && Matches(requiredFormat.Locked, style.Locked)
            && Matches(requiredFormat.Hidden, style.Hidden);
    }

    private static bool Matches<T>(T? expected, T actual)
        where T : struct
        => expected is null || EqualityComparer<T>.Default.Equals(expected.Value, actual);

    private static bool Matches(string? expected, string actual) =>
        expected is null || string.Equals(expected, actual, StringComparison.Ordinal);

    private static bool Matches(CellColor? expected, CellColor? actual) =>
        expected is null || expected.Equals(actual);

    /// <summary>
    /// Invariant display text used for formula-mode search and as a fallback when no workbook
    /// is available. Numbers use the raw double representation; dates use yyyy-MM-dd.
    /// </summary>
    private static string? GetDisplayText(ScalarValue value) => value switch
    {
        BlankValue => null,
        NumberValue n => n.Value.ToString(CultureInfo.InvariantCulture),
        TextValue t => t.Value,
        BoolValue b => b.Value ? "TRUE" : "FALSE",
        DateTimeValue dt => dt.ToDateTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        ErrorValue err => err.Code,
        _ => null
    };

    /// <summary>
    /// Number-format-aware display text for Values-mode search.  Numbers and dates are rendered
    /// through <see cref="NumberFormatter"/> using the cell's applied number format so that
    /// the searchable text matches what the user sees in the grid (e.g. "50%", "$1,000.00").
    /// Text, boolean, and error values are returned as-is; blanks return null.
    /// </summary>
    private static string? GetDisplayTextFormatted(Cell cell, Workbook workbook)
    {
        var value = cell.Value;

        // Fast-path for non-numeric types that are unaffected by number format.
        if (value is BlankValue)  return null;
        if (value is TextValue t) return t.Value;
        if (value is BoolValue b) return b.Value ? "TRUE" : "FALSE";
        if (value is ErrorValue e) return e.Code;

        // For numbers and dates, apply the cell's number format so the displayed text
        // matches the grid rendering (same as NumberFormatter.Format used in the grid).
        var style = workbook.GetStyle(cell.StyleId);
        return NumberFormatter.Format(value, style.NumberFormat, workbook.Uses1904DateSystem);
    }

}
