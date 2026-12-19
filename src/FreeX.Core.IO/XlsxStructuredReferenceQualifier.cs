using System.Text;
using FreeX.Core.Model;

namespace FreeX.Core.IO;

/// <summary>
/// Writes structured references the way Excel stores them in a file. Inside a table, Excel shows
/// <c>[@Qty]</c> and <c>[Qty]</c>, but the file always holds the table-qualified long form:
/// <c>Table1[[#This Row],[Qty]]</c> and <c>Table1[Qty]</c>. <c>Table1[@Qty]</c> is stored as
/// <c>Table1[[#This Row],[Qty]]</c> too. Column names take the header's own case. Text in quotes
/// and references that are already qualified with a long form are left alone.
/// </summary>
internal static class XlsxStructuredReferenceQualifier
{
    public static string Qualify(string formula, Sheet sheet, uint row, uint col)
    {
        if (string.IsNullOrEmpty(formula) || formula.IndexOf('[') < 0 || sheet.StructuredTables.Count == 0)
            return formula;

        var hostTable = FindTable(sheet, row, col);
        var output = new StringBuilder(formula.Length + 32);
        var i = 0;
        while (i < formula.Length)
        {
            var ch = formula[i];
            if (ch == '"')
            {
                var end = SkipString(formula, i);
                output.Append(formula, i, end - i);
                i = end;
                continue;
            }

            if (ch == '\'')
            {
                // A quoted sheet name: copy it whole.
                var end = SkipQuotedName(formula, i);
                output.Append(formula, i, end - i);
                i = end;
                continue;
            }

            if (ch != '[')
            {
                output.Append(ch);
                i++;
                continue;
            }

            var close = FindClosingBracket(formula, i);
            if (close < 0)
            {
                output.Append(formula, i, formula.Length - i);
                break;
            }

            var inner = formula.Substring(i + 1, close - i - 1);
            var tableNameStart = TableNameStart(formula, i);
            StructuredTableModel? table;
            if (tableNameStart < i)
            {
                var name = formula.Substring(tableNameStart, i - tableNameStart);
                table = FindTableByName(sheet, name);
                if (table is null || !inner.StartsWith('@'))
                {
                    output.Append(formula, i, close + 1 - i);
                    i = close + 1;
                    continue;
                }

                // The table name is already in the output; only the selector changes.
                output.Append(LongSelector(inner, table));
            }
            else
            {
                // An external-workbook index such as [1]Sheet1!A1 is not a structured reference.
                if (hostTable is null || IsExternalIndex(formula, inner, close))
                {
                    output.Append(formula, i, close + 1 - i);
                    i = close + 1;
                    continue;
                }

                output.Append(TableName(hostTable));
                output.Append(inner.StartsWith('@') ? LongSelector(inner, hostTable) : "[" + FixColumnCase(inner, hostTable) + "]");
            }

            i = close + 1;
        }

        return output.ToString();
    }

    private static string LongSelector(string inner, StructuredTableModel table)
    {
        var rest = inner[1..];
        if (rest.Length == 0)
            return "[#This Row]";

        var columns = rest.StartsWith('[') ? rest : "[" + rest + "]";
        return "[[#This Row]," + FixColumnCase(columns, table) + "]";
    }

    // Gives each bracketed or bare column name the header's case: [qty] -> [Qty].
    private static string FixColumnCase(string selector, StructuredTableModel table)
    {
        if (!selector.Contains('['))
            return MatchColumn(selector, table);

        var sb = new StringBuilder(selector.Length);
        var i = 0;
        while (i < selector.Length)
        {
            if (selector[i] == '[')
            {
                var end = FindClosingBracket(selector, i);
                if (end < 0)
                {
                    sb.Append(selector, i, selector.Length - i);
                    break;
                }

                sb.Append('[').Append(MatchColumn(selector.Substring(i + 1, end - i - 1), table)).Append(']');
                i = end + 1;
                continue;
            }

            sb.Append(selector[i]);
            i++;
        }

        return sb.ToString();
    }

    private static string MatchColumn(string name, StructuredTableModel table)
    {
        if (name.StartsWith('#'))
            return name;

        foreach (var column in table.Columns)
        {
            if (string.Equals(column.Name, name, StringComparison.OrdinalIgnoreCase))
                return column.Name;
        }

        return name;
    }

    private static StructuredTableModel? FindTable(Sheet sheet, uint row, uint col)
    {
        foreach (var table in sheet.StructuredTables)
        {
            var r = table.Range;
            if (row >= r.Start.Row && row <= r.End.Row && col >= r.Start.Col && col <= r.End.Col)
                return table;
        }

        return null;
    }

    private static StructuredTableModel? FindTableByName(Sheet sheet, string name)
    {
        foreach (var table in sheet.StructuredTables)
        {
            if (string.Equals(TableName(table), name, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(table.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return table;
            }
        }

        return null;
    }

    private static string TableName(StructuredTableModel table) =>
        string.IsNullOrEmpty(table.DisplayName) ? table.Name : table.DisplayName;

    private static int TableNameStart(string formula, int bracket)
    {
        var start = bracket;
        while (start > 0 && (char.IsLetterOrDigit(formula[start - 1]) || formula[start - 1] is '_' or '.' or '\\'))
            start--;

        // A name must not start with a digit, and must not be a function call or a cell reference
        // followed by a bracket; only a letter, underscore or backslash can start a table name.
        if (start < bracket && (char.IsDigit(formula[start]) || formula[start] == '.'))
            return bracket;

        return start;
    }

    private static bool IsExternalIndex(string formula, string inner, int close)
    {
        if (inner.Length == 0)
            return false;
        foreach (var c in inner)
        {
            if (!char.IsDigit(c))
                return false;
        }

        return close + 1 < formula.Length;
    }

    private static int FindClosingBracket(string text, int open)
    {
        var depth = 0;
        for (var i = open; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '\'' && i + 1 < text.Length)
            {
                // An apostrophe escapes the next [, ], # or '.
                i++;
                continue;
            }

            if (c == '[')
                depth++;
            else if (c == ']')
            {
                depth--;
                if (depth == 0)
                    return i;
            }
        }

        return -1;
    }

    private static int SkipString(string text, int start)
    {
        var i = start + 1;
        while (i < text.Length)
        {
            if (text[i] == '"')
            {
                if (i + 1 < text.Length && text[i + 1] == '"')
                {
                    i += 2;
                    continue;
                }

                return i + 1;
            }

            i++;
        }

        return text.Length;
    }

    private static int SkipQuotedName(string text, int start)
    {
        var i = start + 1;
        while (i < text.Length)
        {
            if (text[i] == '\'')
            {
                if (i + 1 < text.Length && text[i + 1] == '\'')
                {
                    i += 2;
                    continue;
                }

                return i + 1;
            }

            i++;
        }

        return text.Length;
    }
}
