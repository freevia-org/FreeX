using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.App.Services;

/// <summary>
/// The number format desktop Excel gives a General cell when a formula is typed into it.
/// Verified against Excel 365 (en-US) through COM: date and time functions bring their own
/// format (=DATE(..)+1 shows a date, =NOW() a date and time, =TIME() h:mm AM/PM), the
/// financial PMT/PV/FV/NPV family shows currency, a reference takes the format of the cell it
/// points to (=A3+7 under a date stays a date, =A2+0.1 under a percent stays a percent), and
/// that format carries through + and -, unary minus, SUM, AVERAGE and ROUND but not through *,
/// /, MAX, IF or text functions.
/// </summary>
public static class FormulaEntryNumberFormatPlanner
{
    private const string ShortDate = "m/d/yyyy";
    private const string Currency = "$#,##0.00_);[Red]($#,##0.00)";

    public static string? Infer(FormulaNode formula, Workbook workbook, SheetId sheetId, int depth = 0)
    {
        if (depth > 32)
            return null;

        switch (formula)
        {
            case CellRefNode cell:
                return FormatOf(workbook, sheetId, cell.SheetName, cell.ColumnNumber, cell.Row);
            case RangeRefNode { SpanKind: SpanReferenceKind.CellRange, EndSheetName: null } range:
                return FormatOf(workbook, sheetId, range.SheetName ?? range.Start.SheetName, range.Start.ColumnNumber, range.Start.Row);
            case UnaryOpNode { Operator: UnaryOperator.Negate } unary:
                return Infer(unary.Operand, workbook, sheetId, depth + 1);
            case BinaryOpNode { Operator: BinaryOperator.Add or BinaryOperator.Subtract } binary:
                return Infer(binary.Left, workbook, sheetId, depth + 1) ?? Infer(binary.Right, workbook, sheetId, depth + 1);
            case FunctionCallNode call:
                return InferFunction(call, workbook, sheetId, depth);
            default:
                return null;
        }
    }

    private static string? InferFunction(FunctionCallNode call, Workbook workbook, SheetId sheetId, int depth)
    {
        switch (call.FunctionName.ToUpperInvariant())
        {
            case "DATE":
            case "TODAY":
                return ShortDate;
            case "NOW":
                return "m/d/yyyy h:mm";
            case "TIME":
                return "h:mm AM/PM";
            case "PMT":
            case "PV":
            case "FV":
            case "NPV":
            case "IPMT":
            case "PPMT":
                return Currency;
            case "SUM":
            case "AVERAGE":
            case "ROUND":
            case "ROUNDUP":
            case "ROUNDDOWN":
                return call.Arguments.Count > 0 ? Infer(call.Arguments[0], workbook, sheetId, depth + 1) : null;
            default:
                return null;
        }
    }

    private static string? FormatOf(Workbook workbook, SheetId sheetId, string? sheetName, uint column, uint row)
    {
        var sheet = sheetName is null ? workbook.GetSheet(sheetId) : workbook.Sheets.FirstOrDefault(s => string.Equals(s.Name, sheetName, StringComparison.OrdinalIgnoreCase));
        if (sheet is null || column == 0 || row == 0)
            return null;

        var styleId = sheet.GetCell(row, column)?.StyleId ?? sheet.GetStyleOnly(row, column);
        if (styleId is not { } id)
            return null;

        var format = workbook.GetStyle(id).NumberFormat;
        return string.IsNullOrEmpty(format) || format == "General" || format == "@" ? null : format;
    }
}
