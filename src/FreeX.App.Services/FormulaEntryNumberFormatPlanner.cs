using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.App.Services;

/// <summary>
/// The number format desktop Excel gives a General cell when a formula is typed into it,
/// measured by typing formulas into Excel 365 (en-US) with the side-by-side harness. Date and
/// time functions bring their own format, the PMT family shows currency, and a referenced cell's
/// format carries through + and - (unless both sides are dates of the same kind, as in a date
/// difference), through *, / and ^ (except a percent, and except a function's own format), and
/// through SUM, AVERAGE, MAX, MIN, MEDIAN, INT and ROUND (but not ABS, IF or lookups).
/// </summary>
public static class FormulaEntryNumberFormatPlanner
{
    private const string ShortDate = "m/d/yyyy";

    private readonly record struct InferredFormat(string Format, bool FromReference)
    {
        public bool IsDate => IsDateFormat(Format);
        public bool IsPercent => Format.Contains('%', StringComparison.Ordinal);
    }

    public static string? Infer(FormulaNode formula, Workbook workbook, SheetId sheetId) =>
        InferCore(formula, workbook, sheetId, 0)?.Format;

    private static InferredFormat? InferCore(FormulaNode formula, Workbook workbook, SheetId sheetId, int depth)
    {
        if (depth > 32)
            return null;

        switch (formula)
        {
            case CellRefNode cell:
                return FromReference(FormatOf(workbook, sheetId, cell.SheetName, cell.ColumnNumber, cell.Row));
            case RangeRefNode { SpanKind: SpanReferenceKind.CellRange, EndSheetName: null } range:
                return FromReference(FormatOf(workbook, sheetId, range.SheetName ?? range.Start.SheetName, range.Start.ColumnNumber, range.Start.Row));
            case UnaryOpNode { Operator: UnaryOperator.Negate or UnaryOperator.Plus } unary:
                return InferCore(unary.Operand, workbook, sheetId, depth + 1);
            case UnaryOpNode { Operator: UnaryOperator.Percent }:
                return new InferredFormat("0%", false);
            case BinaryOpNode { Operator: BinaryOperator.Add or BinaryOperator.Subtract } binary:
            {
                var left = InferCore(binary.Left, workbook, sheetId, depth + 1);
                var right = InferCore(binary.Right, workbook, sheetId, depth + 1);
                if (left is { IsDate: true } l && right is { IsDate: true } r && l.FromReference == r.FromReference)
                    return null;
                var sum = left ?? right;
                // A percent plus or minus a fraction (=C2+1%, =C2-0.5, =1%+1) shows two decimals in
                // Excel; a whole number (=C2+1) keeps the percent's own format.
                if (sum is { IsPercent: true } && (HasFractionalLiteral(binary.Left) || HasFractionalLiteral(binary.Right)))
                    return new InferredFormat("0.00%", sum.Value.FromReference);
                return sum;
            }
            case BinaryOpNode { Operator: BinaryOperator.Multiply or BinaryOperator.Divide or BinaryOperator.Power } binary:
            {
                var left = InferCore(binary.Left, workbook, sheetId, depth + 1);
                if (left is { FromReference: true, IsPercent: false })
                    return left;
                var right = InferCore(binary.Right, workbook, sheetId, depth + 1);
                return right is { FromReference: true, IsPercent: false } ? right : null;
            }
            case FunctionCallNode call:
                return InferFunction(call, workbook, sheetId, depth);
            default:
                return null;
        }
    }

    private static bool HasFractionalLiteral(FormulaNode node) => node switch
    {
        NumberNode number => number.Value % 1 != 0,
        UnaryOpNode { Operator: UnaryOperator.Percent, Operand: NumberNode percent } => percent.Value / 100 % 1 != 0,
        UnaryOpNode { Operator: UnaryOperator.Negate } negate => HasFractionalLiteral(negate.Operand),
        BinaryOpNode { Operator: BinaryOperator.Add or BinaryOperator.Subtract } binary =>
            HasFractionalLiteral(binary.Left) || HasFractionalLiteral(binary.Right),
        _ => false,
    };

    private static InferredFormat? FromReference(string? format) =>
        format is null ? null : new InferredFormat(format, FromReference: true);

    private static InferredFormat? InferFunction(FunctionCallNode call, Workbook workbook, SheetId sheetId, int depth)
    {
        switch (call.FunctionName.ToUpperInvariant())
        {
            case "DATE":
            case "TODAY":
                return new InferredFormat(ShortDate, false);
            case "NOW":
                return new InferredFormat("m/d/yyyy h:mm", false);
            case "TIME":
                return new InferredFormat("h:mm AM/PM", false);
            case "PMT":
            case "PV":
            case "FV":
            case "NPV":
            case "IPMT":
            case "PPMT":
                return new InferredFormat(CurrencyFormat(System.Globalization.CultureInfo.CurrentCulture), false);
            case "IRR":
            case "RATE":
                // Excel 365 shows these rates as a whole percent.
                return new InferredFormat("0%", false);
            case "SUM":
            case "AVERAGE":
            case "MAX":
            case "MIN":
            case "MEDIAN":
            case "INT":
            case "ROUND":
            case "ROUNDUP":
            case "ROUNDDOWN":
            {
                // Excel leaves =SUM(C2,1%) General.
                if (call.Arguments.Any(argument => argument is UnaryOpNode { Operator: UnaryOperator.Percent }))
                    return null;

                var formats = call.Arguments
                    .Select(argument => InferCore(argument, workbook, sheetId, depth + 1))
                    .Where(format => format is not null)
                    .Select(format => format!.Value)
                    .ToList();
                if (formats.Count == 0)
                    return null;

                // Two or more dates in one aggregate (=MAX(A1,A2) over dates) stay General in Excel.
                if (formats.Count > 1 && formats.All(format => format.IsDate))
                    return null;

                return formats[0];
            }
            default:
                return null;
        }
    }

    private static bool IsDateFormat(string format)
    {
        var inQuotes = false;
        for (var i = 0; i < format.Length; i++)
        {
            var ch = format[i];
            if (ch == '"') inQuotes = !inQuotes;
            else if (inQuotes) continue;
            else if (ch is '\\' or '_' or '*') i++;
            else if (ch == '[') { while (i < format.Length && format[i] != ']') i++; }
            else if (ch is 'd' or 'D' or 'y' or 'Y' or 'm' or 'M' or 'h' or 'H') return true;
        }

        return false;
    }

    /// <summary>
    /// Excel's currency format for the user's locale with two decimals and red negatives:
    /// "$#,##0.00_);[Red]($#,##0.00)" in en-US, "#,##0.00 \"€\";[Red]-#,##0.00 \"€\"" in de-DE.
    /// </summary>
    public static string CurrencyFormat(System.Globalization.CultureInfo culture)
    {
        // en-US is Excel's built-in format 8 on every platform. ICU (Linux/macOS) reports the
        // en-US negative pattern as "-$n" where Windows NLS reports "($n)", so don't derive it.
        if (string.Equals(culture.Name, "en-US", StringComparison.OrdinalIgnoreCase))
            return "$#,##0.00_);[Red]($#,##0.00)";

        var info = culture.NumberFormat;
        var symbol = info.CurrencySymbol;
        if (string.IsNullOrEmpty(symbol))
            return "#,##0.00_);[Red](#,##0.00)";

        var quoted = symbol == "$" ? "$" : "\"" + symbol.Replace("\"", string.Empty, StringComparison.Ordinal) + "\"";
        const string number = "#,##0.00";
        var positive = info.CurrencyPositivePattern switch
        {
            1 => number + quoted,
            2 => quoted + " " + number,
            3 => number + " " + quoted,
            _ => quoted + number,
        };

        // .NET negative currency patterns: 0 ($n), 4 (n$), 14 ($ n), 15 (n $) use parentheses.
        var negative = info.CurrencyNegativePattern switch
        {
            0 => "(" + quoted + number + ")",
            4 => "(" + number + quoted + ")",
            14 => "(" + quoted + " " + number + ")",
            15 => "(" + number + " " + quoted + ")",
            1 => "-" + quoted + number,
            2 => quoted + "-" + number,
            3 => quoted + number + "-",
            5 => "-" + number + quoted,
            6 => number + "-" + quoted,
            7 => number + quoted + "-",
            8 => "-" + number + " " + quoted,
            9 => "-" + quoted + " " + number,
            10 => number + " " + quoted + "-",
            11 => quoted + " " + number + "-",
            12 => quoted + " -" + number,
            13 => number + "- " + quoted,
            _ => "-" + positive,
        };

        var pad = negative.EndsWith(')') ? "_)" : string.Empty;
        return positive + pad + ";[Red]" + negative;
    }

    private static string? FormatOf(Workbook workbook, SheetId sheetId, string? sheetName, uint column, uint row)
    {
        var sheet = sheetName is null ? workbook.GetSheet(sheetId) : workbook.Sheets.FirstOrDefault(s => string.Equals(s.Name, sheetName, StringComparison.OrdinalIgnoreCase));
        if (sheet is null || column == 0 || row == 0)
            return null;

        var cell = sheet.GetCell(row, column);
        var styleId = cell?.StyleId ?? sheet.GetStyleOnly(row, column);
        var format = styleId is { } id ? workbook.GetStyle(id).NumberFormat : null;
        if (!string.IsNullOrEmpty(format) && format != "General" && format != "@")
            return format;

        // A typed date keeps its date-ness in the value, with no explicit format; Excel shows it
        // with the default short date and carries that into formulas that use it.
        if (cell is not null && !cell.HasFormula && cell.Value is DateTimeValue date && format != "@")
            return date.Value < 1 ? "h:mm" : date.Value % 1 != 0 ? "m/d/yyyy h:mm" : ShortDate;

        return null;
    }
}
