using System.Globalization;
using FreeX.Core.Commands;
using FreeX.Core.Formula;
using FreeX.Core.IO;
using FreeX.Core.Model;

namespace FreeX.App.Services;

public static class CellEntryParser
{
    /// <summary>
    /// Parses a typed cell-entry string into a <see cref="Cell"/>. When <paramref name="workbook"/>
    /// is supplied, the target <paramref name="address"/>'s current number format is honored the
    /// same way real Excel does: a Text ("@") formatted destination keeps the literal input
    /// verbatim (no numeric/date/formula coercion, matching PasteCommandFactory
    /// .IsDestinationTextFormatted's identical rule for the paste path), and a General-formatted
    /// destination that receives a percent/currency/fraction/time-shaped literal has that shape's
    /// matching number format auto-applied, mirroring Excel's own typed-entry auto-formatting
    /// (R87-formula-number-parse-locale-5-2, R87-formula-number-parse-locale-5-3). Callers that
    /// omit <paramref name="workbook"/> keep the original workbook-agnostic coercion behavior.
    /// </summary>
    public static Cell CreateCell(
        string text,
        CellAddress address,
        bool useR1C1ReferenceStyle,
        Workbook? workbook = null,
        CellAddress? formulaAnchor = null)
    {
        // Excel stores Alt+Enter line breaks as a bare LF. Normalize legacy or externally supplied
        // CRLF text so committed cell values keep that representation across hosts and XLSX saves.
        if (text.Contains('\r'))
            text = text.Replace("\r\n", "\n", StringComparison.Ordinal);

        if (workbook is not null && IsTargetTextFormatted(workbook, address))
        {
            return Cell.FromValue(new TextValue(TruncateToExcelCellTextLimit(text)));
        }

        if (text.StartsWith("=", StringComparison.Ordinal))
        {
            // Real Excel's formula bar refuses to leave edit mode for a formula longer than its
            // documented 8,192-character limit, rejecting the entry outright rather than
            // committing (or silently truncating) the oversized text. Checked against the raw
            // typed text (before any R1C1-to-A1 conversion) since that's what the user actually
            // typed and what Excel's own formula-bar length check would see
            // (R120-formula-entry-nesting-length-validation).
            FormulaEvaluator.ValidateFormulaEntryLength(text);

            var formula = text[1..];
            formula = FormulaTextCultureAdapter.ToInvariantFormulaText(formula, CultureInfo.CurrentCulture);
            if (useR1C1ReferenceStyle)
                formula = FormulaReferenceStyleService.ToA1(formula, address);

            // Real Excel refuses to leave edit mode for genuinely malformed formula syntax (e.g.
            // an unbalanced "=SUM(A1"), offering its "we found an error in this formula" correction
            // prompt instead of committing the broken text. Validate the syntax up front so a
            // parse failure rejects the entry outright (FormulaParseException propagates to the
            // caller, matching the DataValidation-block contract those callers already implement)
            // rather than silently committing unparseable formula text that would otherwise only
            // ever surface as a #VALUE! error later, during recalculation -- RecalcEngine.cs's own
            // FormulaParseException catches exist for the DIFFERENT case of a cell whose formula
            // text was already committed (e.g. loaded from a file whose formula this parser can't
            // handle, such as an external-workbook reference), not for a fresh interactive entry.
            // Excel tidies a committed formula: function names and cell references are
            // upper-cased, and closing parentheses missing only at the very end are added
            // ("=sum(a1:a3" commits as "=SUM(A1:A3)"). Anything still malformed after that is
            // rejected below exactly as before.
            formula = FormulaEntryNormalizer.NormalizeCasing(formula);
            FreeX.Core.Formula.FormulaNode parsedFormula;
            try
            {
                parsedFormula = FormulaEvaluator.ParseFormula(formula);
            }
            catch (FormulaParseException) when (
                FormulaEntryNormalizer.CloseMissingParentheses(formula) is var closed &&
                !string.Equals(closed, formula, StringComparison.Ordinal) &&
                TryParseFormula(closed, out var closedFormula))
            {
                formula = closed;
                parsedFormula = closedFormula!;
            }

            // Real Excel additionally refuses to leave edit mode for a well-known built-in
            // function called with the wrong number of arguments -- e.g. "=IF(A1>0)" (1 argument;
            // IF requires 2 or 3) or "=LEFT(\"x\",1,2,3)" (4 arguments; LEFT allows at most 2) --
            // even though that text is otherwise syntactically valid. Excel's entry-time compiler
            // checks the argument count against the function's known signature and pops its
            // "too few/too many arguments" dialog instead of committing. FreeX previously enforced
            // this arity only during recalculation (see FormulaEvaluator
            // .ValidateBuiltInFunctionArity's own doc comment for the exact call sites), silently
            // committing the malformed shape and only ever surfacing it later as a #VALUE!.
            // Walking the freshly parsed AST here rejects it at entry instead, matching Excel
            // (R120-formula-entry-arity-validation).
            // Real Excel also refuses to leave edit mode for a formula whose deepest chain of one
            // function nested inside another exceeds its documented 64-level function-nesting
            // limit (e.g. 100 nested IF() calls), popping its "too many levels of nesting" error
            // instead of committing. The parser's own EnterNesting/EnterParseFrame checks
            // (FormulaSafetyLimits.MaxParseNesting/MaxParseDepth = 256/512) are purely internal
            // recursion/stack-depth DoS guards -- much larger than Excel's real limit and not a
            // substitute for it -- so a formula built with, say, 100 nested IFs sailed through
            // those unchallenged even though real Excel's formula bar would reject that exact text
            // at entry. Walking the already-parsed AST here closes that gap
            // (R120-formula-entry-nesting-length-validation). One traversal enforces both AST
            // constraints while retaining arity-first error precedence.
            FormulaEvaluator.ValidateFormulaEntryAst(parsedFormula);

            if (!useR1C1ReferenceStyle && formulaAnchor is { } anchor && anchor.Sheet == address.Sheet && anchor != address)
            {
                // Ctrl+Enter copies the active cell's A1 formula to each selected cell. Shift
                // after entry correction so a formula with an auto-closed parenthesis also moves.
                var offset = new PasteOffsetOp((int)address.Row - (int)anchor.Row, (int)address.Col - (int)anchor.Col);
                if (FormulaRewriter.Rewrite(formula, offset, string.Empty) is { } shifted)
                {
                    formula = shifted;
                    parsedFormula = FormulaEvaluator.ParseFormula(formula);
                }
            }

            var formulaCell = Cell.FromFormula(formula);

            // Excel gives a General cell the format the formula implies (=DATE(..) a date,
            // =PMT(..) currency, =A1+1 the format of A1).
            if (workbook is not null && IsTargetFormatGeneral(workbook, address) &&
                FormulaEntryNumberFormatPlanner.Infer(parsedFormula, workbook, address.Sheet) is { } formulaFormat)
            {
                var formulaStyle = workbook.GetStyle(GetTargetStyleId(workbook, address)).Clone();
                formulaStyle.NumberFormat = formulaFormat;
                formulaCell.StyleId = workbook.RegisterStyle(formulaStyle);
            }

            // Excel gives a cell whose formula is a HYPERLINK call the Hyperlink look (underlined,
            // in the theme's hyperlink colour), unless the cell already has its own font colour or
            // underline.
            if (workbook is not null &&
                parsedFormula is FreeX.Core.Formula.FunctionCallNode { FunctionName: var functionName } &&
                functionName.Equals("HYPERLINK", StringComparison.OrdinalIgnoreCase))
            {
                var linkStyle = workbook.GetStyle(formulaCell.StyleId != StyleId.Default
                    ? formulaCell.StyleId
                    : GetTargetStyleId(workbook, address));
                if (!linkStyle.Underline && !linkStyle.DoubleUnderline && !linkStyle.AccountingUnderline &&
                    linkStyle.FontColor == CellStyle.Default.FontColor && linkStyle.FontThemeColor is null)
                {
                    linkStyle = linkStyle.Clone();
                    linkStyle.Underline = true;
                    linkStyle.FontColor = workbook.Theme.ResolveColor(WorkbookThemeColorSlot.Hyperlink);
                    formulaCell.StyleId = workbook.RegisterStyle(linkStyle);
                }
            }

            return formulaCell;
        }

        var value = ParseScalarValue(text, out var inferredNumberFormat);

        // Excel's automatic percent entry: a plain number typed into a cell already formatted as a
        // percentage is read as a percent ("12" becomes 12%, stored 0.12; "0.5" becomes 0.5%).
        if (value is NumberValue { Value: var typedNumber } &&
            workbook is not null && IsTargetFormatPercent(workbook, address) &&
            TryParseFiniteNumber(text, out _))
        {
            value = new NumberValue(ExcelNumericPrecision.CapSignificantDigits(typedNumber / 100.0));
        }

        var cell = Cell.FromValue(value);
        // Excel remembers the apostrophe (xf@quotePrefix), so the entry stays text when it is
        // re-edited or changed by Replace, and in the saved file.
        cell.QuotePrefix = value is TextValue && text.StartsWith('\'');

        // Excel turns on Wrap Text for a typed entry that contains a line break, so the row grows
        // to show every line.
        if (value is TextValue { Value: var typedText } && typedText.Contains('\n') && workbook is not null)
        {
            var wrapStyle = workbook.GetStyle(GetTargetStyleId(workbook, address));
            if (!wrapStyle.WrapText)
            {
                wrapStyle = wrapStyle.Clone();
                wrapStyle.WrapText = true;
                cell.StyleId = workbook.RegisterStyle(wrapStyle);
            }
        }

        if (inferredNumberFormat is not null && workbook is not null && IsTargetFormatGeneral(workbook, address))
        {
            var style = workbook.GetStyle(GetTargetStyleId(workbook, address)).Clone();
            style.NumberFormat = inferredNumberFormat;
            cell.StyleId = workbook.RegisterStyle(style);
        }

        return cell;
    }

    private static bool TryParseFormula(string formula, out FreeX.Core.Formula.FormulaNode? parsed)
    {
        try
        {
            parsed = FormulaEvaluator.ParseFormula(formula);
            return true;
        }
        catch (FormulaParseException)
        {
            parsed = null;
            return false;
        }
    }

    private static StyleId GetTargetStyleId(Workbook workbook, CellAddress address)
    {
        var sheet = workbook.GetSheet(address.Sheet);
        if (sheet is null)
            return StyleId.Default;

        return sheet.GetEffectiveStyleId(address.Row, address.Col);
    }

    // Mirrors PasteCommandFactory.IsDestinationTextFormatted / FindReplaceService's identical
    // "@"-format check for the paste and find/replace-re-parse paths respectively.
    private static bool IsTargetTextFormatted(Workbook workbook, CellAddress address) =>
        workbook.GetStyle(GetTargetStyleId(workbook, address)).NumberFormat == "@";

    private static bool IsTargetFormatPercent(Workbook workbook, CellAddress address)
    {
        var format = workbook.GetStyle(GetTargetStyleId(workbook, address)).NumberFormat;
        if (string.IsNullOrEmpty(format))
            return false;

        // Only the first (positive) section, ignoring quoted text and escaped characters.
        var inQuotes = false;
        for (var i = 0; i < format.Length; i++)
        {
            var ch = format[i];
            if (ch == '"') inQuotes = !inQuotes;
            else if (inQuotes) continue;
            else if (ch is '\\' or '_' or '*') i++;
            else if (ch == ';') return false;
            else if (ch == '%') return true;
        }

        return false;
    }

    private static bool IsTargetFormatGeneral(Workbook workbook, CellAddress address) =>
        workbook.GetStyle(GetTargetStyleId(workbook, address)).NumberFormat == "General";

    private static readonly ErrorValue[] TypedErrorLiterals =
    [
        ErrorValue.NA, ErrorValue.DivByZero, ErrorValue.Value, ErrorValue.Ref,
        ErrorValue.Name, ErrorValue.Null, ErrorValue.Num,
    ];

    public static ScalarValue ParseScalarValue(string text) => ParseScalarValue(text, out _);

    /// <summary>
    /// Parses typed text like <see cref="ParseScalarValue(string)"/> and also returns the number
    /// format Excel picks from its shape, or null for General.
    /// </summary>
    public static ScalarValue ParseScalarValue(string text, out string? inferredNumberFormat)
    {
        inferredNumberFormat = null;

        if (text.Length == 0)
        {
            return BlankValue.Instance;
        }

        // Excel's text-escape convention: a leading apostrophe forces the typed entry to be kept
        // as text (apostrophe stripped), e.g. '007 -> "007". Mirrors PasteCommandFactory
        // .ParseClipboardValue's identical rule for the paste path; must be checked before any
        // numeric/boolean/date coercion below.
        if (text.StartsWith('\''))
        {
            return new TextValue(TruncateToExcelCellTextLimit(text[1..]));
        }

        if (TryParseFiniteNumber(text, out var number))
        {
            inferredNumberFormat = InferPlainNumberFormat(text);
            return new NumberValue(number);
        }

        // A typed error literal (#N/A, #DIV/0! ...) is stored as that error, as in Excel.
        if (text.Length > 1 && text[0] == '#' && TypedErrorLiterals.FirstOrDefault(error =>
                text.Equals(error.Code, StringComparison.OrdinalIgnoreCase)) is { } typedError)
            return typedError;

        if (text.Equals("TRUE", StringComparison.OrdinalIgnoreCase) ||
            text.Equals("FALSE", StringComparison.OrdinalIgnoreCase))
        {
            return new BoolValue(text.Equals("TRUE", StringComparison.OrdinalIgnoreCase));
        }

        // Excel auto-converts a handful of other common typed literal shapes into a numeric/date
        // value even though the plain-number parse above never sees '%', '$', or a date/fraction
        // separator. Fraction is checked before date because a strict "<int> <int>/<int>" shape
        // (e.g. "1 1/2") is otherwise also accepted by DateTime.TryParse below as a nonsensical
        // date - claim the unambiguous fraction shape first.
        if (TryParsePercent(text, out var percentValue))
        {
            inferredNumberFormat = HasDecimalDigits(text) ? "0.00%" : "0%";
            return new NumberValue(percentValue);
        }

        if (TryParseCurrency(text, out var currencyValue))
        {
            // Excel's built-in formats 8 and 6 (checked against desktop Excel, en-US).
            inferredNumberFormat = HasDecimalDigits(text) ? "$#,##0.00_);[Red]($#,##0.00)" : "$#,##0_);[Red]($#,##0)";
            return new NumberValue(currencyValue);
        }

        if (TryParseEuroPrefixed(text, out var euroValue))
        {
            // Typed "€5" in desktop Excel (en-US) becomes 5 shown with the generic euro format.
            inferredNumberFormat = HasDecimalDigits(text)
                ? "[$€-2] #,##0.00;[Red]-[$€-2] #,##0.00"
                : "[$€-2] #,##0;[Red]-[$€-2] #,##0";
            return new NumberValue(euroValue);
        }

        if (TryParseMixedFraction(text, out var fractionValue))
        {
            inferredNumberFormat = "# ?/?";
            return new NumberValue(fractionValue);
        }

        if (TryParseClockDurationEntry(text, out var clockValue, out var clockFormat))
        {
            inferredNumberFormat = clockFormat;
            return new DateTimeValue(clockValue);
        }

        // Excel's fictitious 1900 leap day ("2/29/1900" / "1900-02-29") cannot be represented as
        // a real .NET DateTime (1900 is not a leap year), so it must be special-cased directly
        // to serial 60 before the general DateTime-based parse below - which would otherwise
        // fail for this literal and leave the cell as plain text. Mirrors the same special-case
        // already applied to DATEVALUE()/TIMEVALUE() in BuiltInFunctions.
        if (BuiltInFunctions.TryParseExcelFakeLeapDayText(text, out var fakeLeapDaySerial))
        {
            // Excel shows and saves it as a date (2/29/1900). Serial 60 has no .NET DateTime, so it
            // gets an explicit date format instead of relying on the value's date type.
            inferredNumberFormat = "m/d/yyyy";
            return new DateTimeValue(fakeLeapDaySerial);
        }

        if (ExcelDateEntryParser.TryParseCurrentCulture(text, allowTimeOnly: true, out var dateTime))
        {
            // A time-only literal (e.g. "15:30", "3:30 PM") has no date component;
            // ExcelDateEntryParser's NoCurrentDateDefault parse synthesizes
            // DateTime.MinValue's date (0001-01-01) for the missing date part rather than
            // today's date. Such a value is an Excel time-of-day serial (< 1, e.g. 0.645833...
            // for 15:30), not a real date, so it must bypass DateTimeValue.FromDateTime's OADate
            // conversion entirely -- DateTime.ToOADate() throws for years before 100 AD, and even
            // if it didn't, the corrected serial math only applies to genuine dates.
            if (dateTime.Date == DateTime.MinValue.Date)
            {
                inferredNumberFormat = InferTimeNumberFormat(text);
                return new DateTimeValue(dateTime.TimeOfDay.TotalDays);
            }

            inferredNumberFormat = InferDateNumberFormat(text);
            return DateTimeValue.FromDateTime(dateTime);
        }

        return new TextValue(TruncateToExcelCellTextLimit(text));
    }

    // Real Excel's hard cap on how much literal text a single cell can hold (see
    // PasteCommandFactory.TruncateToExcelCellTextLimit's identical rule for the external-clipboard
    // paste path, which this mirrors). A typed entry that exceeds this was previously accepted
    // uncapped -- the cell would carry text longer than a real XLSX cell can validly hold, so the
    // workbook saves fine here but real Excel then truncates it on open, silently losing data the
    // user believed was saved intact. Real Excel truncates the typed text to this limit rather than
    // rejecting the entry outright, so mirror that here rather than erroring the cell out.
    private const int ExcelCellTextLimit = Free.Shared.IO.SurrogateSafeTruncation.SpreadsheetCellTextLimit;

    // r200: one implementation, in the shared tier -- this cap had three, all cutting mid-surrogate.
    private static string TruncateToExcelCellTextLimit(string text) =>
        Free.Shared.IO.SurrogateSafeTruncation.LimitToCellText(text);

    // Float + AllowThousands so a comma-decimal locale's grouped integer (e.g. de-DE "1.234"
    // meaning 1234, '.' as thousands separator) is honored, not silently misread as a decimal.
    // AllowParentheses recognizes Excel's Lotus-style negative notation (e.g. "(123)" -> -123)
    // for a plain (no currency-symbol) numeric literal, not just the currency-marked form
    // ("($123)") that NumberStyles.Currency already handled via TryParseCurrency below.
    private const NumberStyles NumberEntryStyles =
        NumberStyles.Float | NumberStyles.AllowThousands | NumberStyles.AllowParentheses;

    private static bool TryParseFiniteNumber(string text, out double number)
    {
        // A culture whose thousands separator is itself a whitespace character (e.g. fr-FR's
        // U+202F narrow no-break space) is typed/pasted using whatever whitespace code point the
        // keyboard or source app actually produced -- an ordinary U+0020 or a plain non-breaking
        // U+00A0 -- not necessarily CultureInfo's exact reported separator. double.TryParse alone
        // accepts U+0020 as interchangeable with fr-FR's U+202F but rejects U+00A0, so without this
        // normalization a typed "1<U+00A0>234,56" was misread as text while the visually identical
        // Ctrl+V of the same string (PasteCommandFactory.TryParseCultureGroupedNumber) already
        // parsed correctly. Shares ExcelTextNumberParser's normalizer -- the same rule the paste
        // path and formula-text coercion already use -- rather than growing a fourth hand-written
        // copy of it. No-op for any culture whose separator isn't a single whitespace character
        // (en-US ',', de-DE '.'), so those cultures are untouched.
        text = ExcelTextNumberParser.NormalizeGroupSeparatorSpaceVariants(
            text, CultureInfo.CurrentCulture.NumberFormat.NumberGroupSeparator);

        if (!HasWellFormedDigitGroups(text, CultureInfo.CurrentCulture.NumberFormat))
        {
            number = 0;
            return false;
        }

        if (double.TryParse(text, NumberEntryStyles, CultureInfo.CurrentCulture, out number) &&
            double.IsFinite(number))
        {
            number = ExcelNumericPrecision.CapSignificantDigits(number);
            return true;
        }

        // Only reinterpret using invariant separators when the current-culture attempt failed
        // and the text doesn't contain the current culture's own (non-'.') decimal separator -
        // otherwise a locale-typed value that merely failed to parse could be misread as an
        // invariant-formatted one.
        var currentDecimalSeparator = CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator;
        if (currentDecimalSeparator != "." && text.Contains(currentDecimalSeparator, StringComparison.Ordinal))
        {
            number = 0;
            return false;
        }

        if (double.TryParse(text, NumberEntryStyles, CultureInfo.InvariantCulture, out number) &&
            double.IsFinite(number))
        {
            number = ExcelNumericPrecision.CapSignificantDigits(number);
            return true;
        }

        return false;
    }

    // Trailing '%' (e.g. "50%") -> Excel stores the underlying fraction (0.5), not the literal 50.
    // Excel keeps how a plain number was typed: "1,234" gets "#,##0", "1,234.5" gets "#,##0.00",
    // "1E3" gets "0.00E+00"; a plain "1234" or "12.5" stays General.
    // Desktop Excel (en-US) picks the display format from the typed shape: "15:30" -> h:mm,
    // "3:45 PM" / "3 PM" -> h:mm AM/PM, "12:30:45" -> h:mm:ss, "3:45:30 PM" -> h:mm:ss AM/PM.
    private static string InferTimeNumberFormat(string text)
    {
        var hasSeconds = text.Count(c => c == ':') >= 2;
        var hasDesignator = text.Any(char.IsLetter);
        return (hasSeconds, hasDesignator) switch
        {
            (true, true) => "h:mm:ss AM/PM",
            (true, false) => "h:mm:ss",
            (false, true) => "h:mm AM/PM",
            _ => "h:mm",
        };
    }

    // A date typed without a year ("4-Jul", "Jul 4", "3/4") shows as d-mmm, and one with a month
    // name and a year ("4-Jul-2026") as d-mmm-yy. A month and a full year with no day ("Dec 2026",
    // "December 2026", "2026 Dec", "12/2026") is the 1st of that month and shows as mmm-yy, as in
    // Excel. Other dates keep the default short date.
    private static string? InferDateNumberFormat(string text)
    {
        if (text.Contains(':'))
            return null;

        var digitGroups = 0;
        var hasYearGroup = false;
        var groupLength = 0;
        foreach (var c in text)
        {
            if (char.IsDigit(c))
            {
                if (groupLength == 0)
                    digitGroups++;
                groupLength++;
                if (groupLength >= 3)
                    hasYearGroup = true;
            }
            else
            {
                groupLength = 0;
            }
        }

        var hasMonthName = text.Any(char.IsLetter);
        if (hasMonthName)
            return digitGroups == 1 ? (hasYearGroup ? "mmm-yy" : "d-mmm") : digitGroups == 2 ? "d-mmm-yy" : null;

        return digitGroups == 2 ? (hasYearGroup ? "mmm-yy" : "d-mmm") : null;
    }

    private static string? InferPlainNumberFormat(string text)
    {
        var culture = CultureInfo.CurrentCulture.NumberFormat;
        if (text.Contains('E', StringComparison.OrdinalIgnoreCase))
            return "0.00E+00";

        if (!string.IsNullOrEmpty(culture.NumberGroupSeparator) &&
            text.Contains(culture.NumberGroupSeparator, StringComparison.Ordinal))
        {
            return HasDecimalDigits(text) ? "#,##0.00" : "#,##0";
        }

        return null;
    }

    private static bool HasDecimalDigits(string text)
    {
        var separator = CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator;
        var index = text.IndexOf(separator, StringComparison.Ordinal);
        return index >= 0 && index + separator.Length < text.Length &&
            char.IsAsciiDigit(text[index + separator.Length]);
    }

    private static bool TryParsePercent(string text, out double value)
    {
        value = default;
        if (text.Length < 2 || text[^1] != '%')
            return false;

        if (!TryParseFiniteNumber(text[..^1], out var number))
            return false;

        value = number / 100d;
        return true;
    }

    // A '$' sign is Excel's ASCII currency-entry marker (e.g. "$5") regardless of the current
    // culture's own currency symbol, so it is always parsed against en-US currency formatting.
    private static bool TryParseCurrency(string text, out double value)
    {
        value = default;
        if (!text.Contains('$'))
            return false;

        if (!double.TryParse(text, NumberStyles.Currency, CultureInfo.GetCultureInfo("en-US"), out value) ||
            !double.IsFinite(value))
        {
            value = default;
            return false;
        }

        value = ExcelNumericPrecision.CapSignificantDigits(value);
        return true;
    }

    // "€5", "€5.50", "€1,234", "-€5" and "€-5": Excel en-US reads a leading euro sign as currency.
    private static bool TryParseEuroPrefixed(string text, out double value)
    {
        value = default;
        var negative = false;
        var body = text;
        if (body.StartsWith('-'))
        {
            negative = true;
            body = body[1..];
        }

        if (!body.StartsWith('€'))
            return false;

        body = body[1..];
        if (body.Length == 0 || body.Contains('€') || body.Contains('$'))
            return false;

        if (!double.TryParse(body, NumberStyles.AllowLeadingSign | NumberStyles.AllowThousands | NumberStyles.AllowDecimalPoint,
                CultureInfo.GetCultureInfo("en-US"), out value) ||
            !double.IsFinite(value) ||
            (negative && value < 0))
        {
            value = default;
            return false;
        }

        value = ExcelNumericPrecision.CapSignificantDigits(negative ? -value : value);
        return true;
    }

    // Excel reads a thousands separator only when at least three digits follow it: "1,234",
    // "1234,567" and even "1,234,5678" are numbers, but "1,2,3" or "12,34" stay text (checked in
    // desktop Excel, en-US).
    private static bool HasWellFormedDigitGroups(string text, NumberFormatInfo format)
    {
        var group = format.NumberGroupSeparator;
        if (string.IsNullOrEmpty(group) || !text.Contains(group, StringComparison.Ordinal) || char.IsWhiteSpace(group[0]))
            return true;

        var decimalIndex = text.IndexOf(format.NumberDecimalSeparator, StringComparison.Ordinal);
        var integerPart = decimalIndex >= 0 ? text[..decimalIndex] : text;
        var exponentIndex = integerPart.IndexOfAny(['E', 'e']);
        if (exponentIndex >= 0)
            integerPart = integerPart[..exponentIndex];
        if (decimalIndex >= 0 && text.IndexOf(group, decimalIndex, StringComparison.Ordinal) >= 0)
            return false;

        var groups = integerPart.Split(group);
        for (var i = 1; i < groups.Length; i++)
        {
            var digits = groups[i].TrimEnd(')', ' ');
            if (digits.Length < 3 || !digits.All(char.IsAsciiDigit))
                return false;
        }

        return groups[0].Any(char.IsAsciiDigit);
    }

    // A clock entry with no AM/PM that DateTime parsing rejects or misreads, matched to Excel:
    // "24:30" or "100:00" (hours past a day) is a duration shown as [h]:mm:ss, "10:" is 10:00
    // shown as h:mm, and "13:00:00.5" (fractional seconds) is shown as mm:ss.0.
    private static bool TryParseClockDurationEntry(string text, out double value, out string? format)
    {
        value = 0;
        format = null;
        if (CultureInfo.CurrentCulture.DateTimeFormat.TimeSeparator != ":")
            return false;

        var match = System.Text.RegularExpressions.Regex.Match(
            text.Trim(),
            @"^(\d{1,4}):(?:(\d{1,2})(?::(\d{1,2})(\.\d+)?)?)?$",
            System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        if (!match.Success)
            return false;

        var hours = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
        var hasMinutes = match.Groups[2].Success;
        var minutes = hasMinutes ? int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture) : 0;
        var seconds = match.Groups[3].Success ? int.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture) : 0;
        var hasFraction = match.Groups[4].Success;
        var fraction = hasFraction ? double.Parse("0" + match.Groups[4].Value, CultureInfo.InvariantCulture) : 0;
        if (minutes > 59 || seconds > 59)
            return false;

        if (hours >= 24)
        {
            if (hasFraction)
                return false;
            format = "[h]:mm:ss";
        }
        else if (hasFraction)
        {
            format = "mm:ss.0";
        }
        else if (!hasMinutes)
        {
            format = "h:mm";
        }
        else
        {
            // An ordinary h:mm or h:mm:ss clock time; the DateTime path below already reads it.
            return false;
        }

        value = (hours * 3600d + minutes * 60d + seconds + fraction) / 86400d;
        return true;
    }

    // Mixed-number fraction entry (e.g. "1 1/2" -> 1.5, "0 1/2" -> 0.5). Requires a whole part
    // plus a space before the "n/d", matching Excel's own typed-entry convention - a bare "n/d"
    // with no leading whole part/space (e.g. "1/2") is a date to Excel, not a fraction.
    private static bool TryParseMixedFraction(string text, out double value)
    {
        value = default;
        var parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 2)
            return false;

        var slashIndex = parts[1].IndexOf('/');
        if (slashIndex <= 0 || slashIndex == parts[1].Length - 1)
            return false;

        if (!long.TryParse(parts[0], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var whole))
            return false;

        if (!long.TryParse(parts[1].AsSpan(0, slashIndex), NumberStyles.None, CultureInfo.InvariantCulture, out var numerator) ||
            !long.TryParse(parts[1].AsSpan(slashIndex + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var denominator) ||
            denominator == 0)
        {
            return false;
        }

        var fraction = (double)numerator / denominator;
        value = whole < 0 ? whole - fraction : whole + fraction;
        return true;
    }

}
