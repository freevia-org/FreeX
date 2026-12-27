using System.Text;
using System.Text.RegularExpressions;
using FreeX.Core.Model;

namespace FreeX.App.Services;

/// <summary>
/// Excel's range auto-extension on entry: typing a number into an empty cell that sits between the
/// end of a one-column (or one-row) range and the formula that uses it, such as a new row inserted
/// just above a <c>=SUM(B2:B4)</c> total, extends that reference to take in the new cell.
/// </summary>
public static partial class FormulaRangeAutoExtender
{
    public static (CellAddress Address, Cell NewCell)? TryPlan(Sheet sheet, CellAddress entered, Cell newCell, Cell? previousCell)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentNullException.ThrowIfNull(newCell);
        if (newCell.HasFormula || newCell.Value is not NumberValue)
            return null;
        if (previousCell is not null && (previousCell.HasFormula || previousCell.Value is not BlankValue))
            return null;

        if (entered.Row > 1 && entered.Row < CellAddress.MaxRow &&
            TryExtend(sheet, new CellAddress(entered.Sheet, entered.Row + 1, entered.Col), entered, vertical: true) is { } below)
        {
            return below;
        }

        if (entered.Col > 1 && entered.Col < CellAddress.MaxCol &&
            TryExtend(sheet, new CellAddress(entered.Sheet, entered.Row, entered.Col + 1), entered, vertical: false) is { } right)
        {
            return right;
        }

        return null;
    }

    private static (CellAddress, Cell)? TryExtend(Sheet sheet, CellAddress formulaAddress, CellAddress entered, bool vertical)
    {
        // A legacy (Ctrl+Shift+Enter) array formula has a fixed extent that a plain rewrite would lose.
        if (sheet.GetCell(formulaAddress) is not { HasFormula: true } formulaCell || formulaCell.FormulaText is not { } text ||
            formulaCell.LegacyArrayRows > 0 || formulaCell.LegacyArrayCols > 0)
        {
            return null;
        }

        var changed = false;
        var result = new StringBuilder(text.Length + 2);
        foreach (var segment in SplitProtectedReferences(text))
        {
            if (segment.IsProtected)
            {
                result.Append(text, segment.Start, segment.Length);
                continue;
            }

            var piece = text.Substring(segment.Start, segment.Length);
            result.Append(RangeReference().Replace(piece, match =>
            {
                if (!TryParse(match, out var startCol, out var startRow, out var endCol, out var endRow))
                    return match.Value;

                bool extends = vertical
                    ? startCol == entered.Col && endCol == entered.Col && endRow == entered.Row - 1 && startRow <= endRow
                    : startRow == entered.Row && endRow == entered.Row && endCol == entered.Col - 1 && startCol <= endCol;
                if (!extends)
                    return match.Value;

                changed = true;
                var g = match.Groups;
                var start = match.Value[..(match.Value.IndexOf(':') + 1)];
                return vertical
                    ? $"{start}{g["ec"].Value}{g["ecol"].Value}{g["er"].Value}{entered.Row}"
                    : $"{start}{g["ec"].Value}{ColumnName(entered.Col)}{g["er"].Value}{g["erow"].Value}";
            }));
        }

        if (!changed)
            return null;

        var extended = Cell.FromFormula(result.ToString());
        extended.StyleId = formulaCell.StyleId;
        extended.ArrayMode = formulaCell.ArrayMode;
        extended.IgnoreFormulaError = formulaCell.IgnoreFormulaError;
        return (formulaAddress, extended);
    }

    private static bool TryParse(Match match, out uint startCol, out uint startRow, out uint endCol, out uint endRow)
    {
        startCol = ColumnNumber(match.Groups["scol"].Value);
        endCol = ColumnNumber(match.Groups["ecol"].Value);
        var okStart = uint.TryParse(match.Groups["srow"].Value, out startRow);
        var okEnd = uint.TryParse(match.Groups["erow"].Value, out endRow);
        return okStart && okEnd && startCol is > 0 and <= CellAddress.MaxCol && endCol is > 0 and <= CellAddress.MaxCol;
    }

    private static uint ColumnNumber(string letters)
    {
        uint value = 0;
        foreach (var ch in letters.ToUpperInvariant())
            value = value * 26 + (uint)(ch - 'A' + 1);
        return value;
    }

    private static string ColumnName(uint column)
    {
        var name = new StringBuilder();
        while (column > 0)
        {
            var remainder = (column - 1) % 26;
            name.Insert(0, (char)('A' + remainder));
            column = (column - 1) / 26;
        }
        return name.ToString();
    }

    private readonly record struct Segment(int Start, int Length, bool IsProtected);

    // Formula strings, quoted sheet names and structured references can contain text that looks
    // like an A1 range. Leave their contents untouched, including escaped quotes and brackets.
    private static IEnumerable<Segment> SplitProtectedReferences(string text)
    {
        var start = 0;
        var i = 0;
        while (i < text.Length)
        {
            var delimiter = text[i];
            if (delimiter is not ('"' or '\'' or '['))
            {
                i++;
                continue;
            }

            if (i > start)
                yield return new Segment(start, i - start, false);
            var protectedStart = i++;
            if (delimiter == '[')
            {
                var depth = 1;
                while (i < text.Length && depth > 0)
                {
                    if (text[i] == '\'' && i + 1 < text.Length && "[]#'@".Contains(text[i + 1]))
                    {
                        i += 2;
                        continue;
                    }
                    if (text[i] == '[') depth++;
                    if (text[i] == ']') depth--;
                    i++;
                }
            }
            else
            {
                while (i < text.Length)
                {
                    if (text[i] != delimiter)
                    {
                        i++;
                        continue;
                    }
                    if (i + 1 < text.Length && text[i + 1] == delimiter)
                    {
                        i += 2;
                        continue;
                    }
                    i++;
                    break;
                }
            }

            yield return new Segment(protectedStart, i - protectedStart, true);
            start = i;
        }

        if (start < text.Length)
            yield return new Segment(start, text.Length - start, false);
    }

    // An unqualified A1 range such as B2:B4 or $B$2:$B4 (a sheet-qualified or structured reference
    // is left alone: the character before must not be part of a name, '!' or ']').
    [GeneratedRegex(@"(?<![A-Za-z0-9_.!\]'$])(?<s>\$?)(?<scol>[A-Za-z]{1,3})(?<sr>\$?)(?<srow>\d{1,7}):(?<ec>\$?)(?<ecol>[A-Za-z]{1,3})(?<er>\$?)(?<erow>\d{1,7})(?![A-Za-z0-9_(!])")]
    private static partial Regex RangeReference();
}
