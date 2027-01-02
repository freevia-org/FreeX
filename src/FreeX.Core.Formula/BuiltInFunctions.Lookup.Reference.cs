using FreeX.Core.Model;

namespace FreeX.Core.Formula;

public static partial class BuiltInFunctions
{
    private static ScalarValue Row(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args.Count == 0) return ctx.CurrentCellAddress is { } cell
            ? new NumberValue(cell.Row)
            : ErrorValue.Value;
        if (args[0] is ErrorValue e) return e;
        if (args[0] is RangeValue rv) return RowNumbers(rv);
        return ErrorValue.Value;
    }

    private static ScalarValue Column(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args.Count == 0) return ctx.CurrentCellAddress is { } cell
            ? new NumberValue(cell.Col)
            : ErrorValue.Value;
        if (args[0] is ErrorValue e) return e;
        if (args[0] is RangeValue rv) return ColumnNumbers(rv);
        return ErrorValue.Value;
    }

    private static ScalarValue RowNumbers(RangeValue range)
    {
        if (range.RowCount == 1) return new NumberValue(range.StartRow);

        var cells = new ScalarValue[range.RowCount, 1];
        for (int r = 0; r < range.RowCount; r++)
            cells[r, 0] = new NumberValue(range.StartRow + r);
        return new RangeValue(cells, range.StartRow, range.StartCol) { SheetName = range.SheetName };
    }

    private static ScalarValue ColumnNumbers(RangeValue range)
    {
        if (range.ColCount == 1) return new NumberValue(range.StartCol);

        var cells = new ScalarValue[1, range.ColCount];
        for (int c = 0; c < range.ColCount; c++)
            cells[0, c] = new NumberValue(range.StartCol + c);
        return new RangeValue(cells, range.StartRow, range.StartCol) { SheetName = range.SheetName };
    }

    private static ScalarValue Rows(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args[0] is ErrorValue e) return e;
        if (args[0] is RangeValue rv) return new NumberValue(rv.ReferenceRowCount);
        return new NumberValue(1);
    }

    private static ScalarValue Columns(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args[0] is ErrorValue e) return e;
        if (args[0] is RangeValue rv) return new NumberValue(rv.ReferenceColCount);
        return new NumberValue(1);
    }

    private static ScalarValue Areas(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args[0] is ErrorValue e) return e;
        // R93-AREAS-union-value-model: a UnionNode argument (e.g. the "(A1:B2,D5,F1:F10)" in
        // AREAS((A1:B2,D5,F1:F10))) evaluates to a UnionValue -- AREAS reports its area count
        // directly, rather than the always-1 a single RangeValue reports.
        if (args[0] is UnionValue union) return new NumberValue(union.Areas.Count);
        if (args[0] is RangeValue) return new NumberValue(1);
        return ErrorValue.Value;
    }

    private static ScalarValue SheetFunc(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args.Count == 0)
            return TryGetCurrentSheetIndex(ctx, out var currentIndex)
                ? new NumberValue(currentIndex)
                : ErrorValue.NA;

        if (args[0] is ErrorValue e) return e;
        if (args[0] is RangeValue { IsSheetReference: true } range)
        {
            var sheetName = range.SheetName ?? ctx.CurrentSheet?.Name;
            return sheetName is not null && TryGetSheetIndex(ctx, sheetName, out var rangeIndex)
                ? new NumberValue(rangeIndex)
                : ErrorValue.NA;
        }

        if (args[0] is not (TextValue or DirectTextLiteralValue)) return ErrorValue.NA;
        var requestedSheetName = ToText(args[0]);
        return TryGetSheetIndex(ctx, requestedSheetName, out var sheetIndex)
            ? new NumberValue(sheetIndex)
            : ErrorValue.NA;
    }

    private static ScalarValue SheetsFunc(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args.Count == 0)
        {
            if (ctx.CurrentWorkbook is not null) return new NumberValue(ctx.CurrentWorkbook.SheetCount);
            return ctx.CurrentSheet is not null ? new NumberValue(1) : ErrorValue.NA;
        }

        if (args[0] is ErrorValue e) return e;
        return args[0] is RangeValue { IsSheetReference: true } range ? SheetSpanCount(range, ctx) : ErrorValue.NA;
    }

    /// <summary>
    /// Counts the sheets a reference spans. Per Excel's documented SHEETS behavior ("If reference
    /// refers to multiple sheets, SHEETS returns the number of sheets referred to"), a 3-D sheet-span
    /// reference (e.g. Sheet1:Sheet3!A1) must count every sheet from its start to its end sheet
    /// inclusive, not just report 1. RangeValue only carries a single SheetName, so a span is encoded
    /// as "Start:End" in that field; Excel forbids ':' in an actual sheet name, so seeing one there
    /// unambiguously means a span rather than a plain single-sheet reference.
    /// </summary>
    private static ScalarValue SheetSpanCount(RangeValue range, IEvalContext ctx)
    {
        var sheetName = range.SheetName;
        if (sheetName is null) return new NumberValue(1);

        // A linked book's path can hold a colon ([C:\Data\Book.xlsx]Sheet1), before the span's.
        var colonIndex = sheetName.IndexOf(':', sheetName.IndexOf(']') + 1);
        if (colonIndex < 0) return new NumberValue(1);

        var startName = sheetName[..colonIndex];
        var endName = sheetName[(colonIndex + 1)..];
        if (!TryGetSheetIndex(ctx, startName, out var startIndex) ||
            !TryGetSheetIndex(ctx, endName, out var endIndex))
            return ErrorValue.Ref;

        return new NumberValue(Math.Abs(endIndex - startIndex) + 1);
    }

    private static bool TryGetCurrentSheetIndex(IEvalContext ctx, out int index)
    {
        index = 0;
        var currentSheet = ctx.CurrentSheet;
        if (currentSheet is null) return false;

        if (ctx.CurrentWorkbook is null)
        {
            index = 1;
            return true;
        }

        for (var i = 0; i < ctx.CurrentWorkbook.Sheets.Count; i++)
        {
            if (ctx.CurrentWorkbook.Sheets[i].Id != currentSheet.Id) continue;
            index = i + 1;
            return true;
        }

        return false;
    }

    private static bool TryGetSheetIndex(IEvalContext ctx, string sheetName, out int index)
    {
        index = 0;
        if (ctx.CurrentWorkbook is null)
        {
            if (ctx.CurrentSheet is not null &&
                string.Equals(ctx.CurrentSheet.Name, sheetName, StringComparison.OrdinalIgnoreCase))
            {
                index = 1;
                return true;
            }

            return false;
        }

        for (var i = 0; i < ctx.CurrentWorkbook.Sheets.Count; i++)
        {
            if (!string.Equals(ctx.CurrentWorkbook.Sheets[i].Name, sheetName, StringComparison.OrdinalIgnoreCase))
                continue;
            index = i + 1;
            return true;
        }

        return false;
    }

    private static ScalarValue Address(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        // Coerce arguments in order. A conversion error in an earlier argument takes
        // precedence over an error value supplied by a later argument. Range checks
        // happen after coercion, so ADDRESS(0,1/0) still returns #DIV/0!.
        if (args[0] is ErrorValue e0) return e0;
        double dRow = ToNumber(args[0]);
        if (args[1] is ErrorValue e1) return e1;
        double dCol = ToNumber(args[1]);
        if (args.Count > 2 && args[2] is ErrorValue e2) return e2;
        double rawAbsNum = args.Count > 2 ? ToNumber(args[2]) : 1;
        if (args.Count > 3 && args[3] is ErrorValue e3) return e3;
        bool useA1 = true;
        if (args.Count > 3 && !TryDirectLogicalBool(args[3], out useA1)) return ErrorValue.Value;
        if (args.Count > 4 && args[4] is ErrorValue e4) return e4;
        if (!double.IsFinite(dRow) || !double.IsFinite(dCol) || !double.IsFinite(rawAbsNum)) return ErrorValue.Value;
        int rowNum = (int)dRow, colNum = (int)dCol, absNum = (int)rawAbsNum;
        if (rowNum < 1 || rowNum > (int)CellAddress.MaxRow ||
            colNum < 1 || colNum > (int)CellAddress.MaxCol || absNum is not (1 or 2 or 3 or 4)) return ErrorValue.Value;
        string? sheetText = args.Count > 4 && args[4] is not BlankValue ? ToText(args[4]) : null;
        string colLetter = CellAddress.NumberToColumnName((uint)colNum);
        bool colAbs = absNum is 1 or 3;
        bool rowAbs = absNum is 1 or 2;
        string addr = useA1
            ? $"{(colAbs ? "$" : "")}{colLetter}{(rowAbs ? "$" : "")}{rowNum}"
            : $"{(rowAbs ? $"R{rowNum}" : $"R[{rowNum}]")}{(colAbs ? $"C{colNum}" : $"C[{colNum}]")}";
        if (sheetText is not null)
            addr = $"{(sheetText.Length == 0 ? "" : FormatAddressSheetText(sheetText))}!{addr}";
        return new TextValue(addr);
    }

    private static string FormatAddressSheetText(string sheetText)
    {
        // ADDRESS treats a valid bracketed workbook prefix as part of the qualifier.
        // The workbook and sheet text must both be safe to display without quotes.
        if (sheetText.Length >= 3 && sheetText[0] == '[')
        {
            var close = sheetText.IndexOf(']');
            if (close > 1 && sheetText[1..close].All(SheetNameFormatter.IsUnquotedSheetNameChar))
            {
                var sheet = sheetText[(close + 1)..];
                if (sheet.Length == 0 ||
                    (!char.IsDigit(sheet[0]) && sheet[0] != '.' && sheet.All(SheetNameFormatter.IsUnquotedSheetNameChar)))
                    return sheetText;
            }
        }

        // Excel recognizes a valid R1C1 row selector even when its column is zero.
        // An out-of-range or zero row selector is ordinary sheet text.
        if (TryClassifyAddressR1C1(sheetText, out var isReference))
            return isReference ? $"'{sheetText}'" : sheetText;

        if (IsDottedAddressReference(sheetText))
            return "'" + sheetText + "'";

        if (StartsWithAddressReferenceSelector(sheetText))
            return "'" + sheetText.Replace("'", "''", StringComparison.Ordinal) + "'";

        // Excel reserves both R and C as standalone reference selectors in ADDRESS.
        if (sheetText.Length == 1 && sheetText[0] is 'R' or 'r' or 'C' or 'c')
            return $"'{sheetText}'";
        return SheetNameFormatter.QuoteIfNeeded(sheetText);
    }
    private static bool TryClassifyAddressR1C1(string text, out bool isReference)
    {
        isReference = false;
        if (text.Length < 2 || text[0] is not ('R' or 'r'))
            return false;
        var separator = text.IndexOfAny(['C', 'c'], 1);
        if (separator < 0)
            return false;
        var row = text.AsSpan(1, separator - 1);
        var column = text.AsSpan(separator + 1);
        foreach (var ch in row)
            if (!char.IsAsciiDigit(ch)) return false;
        foreach (var ch in column)
            if (!char.IsAsciiDigit(ch)) return false;

        if (row.IsEmpty)
            isReference = column.IsEmpty || CellAddress.TryParse(text, default, out _);
        else
            isReference = uint.TryParse(row, out var number) && number is >= 1 and <= CellAddress.MaxRow;
        return true;
    }
    private static bool StartsWithAddressReferenceSelector(string text)
    {
        // A valid R/C selector followed by identifier characters is quoted by Excel.
        // Dots delimit a different name syntax and are handled by the normal formatter.
        if (text.Length < 2 || text.Contains('.') || text[0] is not ('R' or 'r' or 'C' or 'c'))
            return false;
        var index = 1;
        var limit = text[0] is 'R' or 'r' ? CellAddress.MaxRow : CellAddress.MaxCol;
        if (text[0] is 'R' or 'r' && text[index] is 'C' or 'c')
        {
            index++;
            limit = CellAddress.MaxCol;
        }
        uint number = 0;
        var start = index;
        while (index < text.Length && char.IsAsciiDigit(text[index]))
        {
            var digit = (uint)(text[index++] - '0');
            if (number > (limit - digit) / 10) return false;
            number = number * 10 + digit;
        }
        return index > start && number > 0;
    }
    private static bool IsDottedAddressReference(string text)
    {
        if (!text.Contains('.') || text[0] == '.' || text[^1] == '.')
            return false;
        var parts = text.Split('.', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 2 && parts.All(part => CellAddress.TryParse(part, default, out _));
    }}

