using System.Globalization;
using System.Text;

namespace FreeX.Core.IO.Xlsb;

/// <summary>A 0-based cell rectangle, the RfX/UncheckedRfX shape used throughout BIFF12.</summary>
internal readonly record struct XlsbCellRange(int FirstRow, int LastRow, int FirstColumn, int LastColumn)
{
    public const int MaxRow = 1_048_575;
    public const int MaxColumn = 16_383;

    public static XlsbCellRange Cell(int row, int column) => new(row, row, column, column);

    /// <summary>Parses an A1 cell or range ("B2", "A1:C3", "$A$1", "A:A", "1:3").</summary>
    public static bool TryParse(string? text, out XlsbCellRange range)
    {
        range = default;
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var parts = text.Trim().Replace("$", string.Empty, StringComparison.Ordinal).Split(':');
        if (parts.Length is < 1 or > 2)
            return false;

        if (!TryParseEndpoint(parts[0], out var r1, out var c1))
            return false;
        int r2 = r1, c2 = c1;
        if (parts.Length == 2 && !TryParseEndpoint(parts[1], out r2, out c2))
            return false;

        // Whole columns ("A:B") or whole rows ("1:3").
        if (r1 < 0 && r2 < 0) { r1 = 0; r2 = MaxRow; }
        if (c1 < 0 && c2 < 0) { c1 = 0; c2 = MaxColumn; }
        if (r1 < 0 || r2 < 0 || c1 < 0 || c2 < 0)
            return false;

        range = new XlsbCellRange(Math.Min(r1, r2), Math.Max(r1, r2), Math.Min(c1, c2), Math.Max(c1, c2));
        return true;
    }

    /// <summary>Parses a space-separated sqref list.</summary>
    public static List<XlsbCellRange> ParseList(string? sqref)
    {
        var ranges = new List<XlsbCellRange>();
        if (string.IsNullOrWhiteSpace(sqref))
            return ranges;
        foreach (var token in sqref.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (TryParse(token, out var range))
                ranges.Add(range);
        }
        return ranges;
    }

    // Row or column is -1 when that part is absent.
    private static bool TryParseEndpoint(string text, out int row, out int column)
    {
        row = -1;
        column = -1;
        var i = 0;
        var col = 0;
        while (i < text.Length && char.IsAsciiLetter(text[i]))
        {
            col = col * 26 + (char.ToUpperInvariant(text[i]) - 'A' + 1);
            if (col > MaxColumn + 1)
                return false;
            i++;
        }
        if (i > 0)
            column = col - 1;

        if (i < text.Length)
        {
            if (!int.TryParse(text.AsSpan(i), NumberStyles.None, CultureInfo.InvariantCulture, out var r) ||
                r < 1 || r > MaxRow + 1)
            {
                return false;
            }
            row = r - 1;
        }

        return row >= 0 || column >= 0;
    }

    public static string ColumnName(int column)
    {
        var builder = new StringBuilder(3);
        var value = column + 1;
        while (value > 0)
        {
            var remainder = (value - 1) % 26;
            builder.Insert(0, (char)('A' + remainder));
            value = (value - 1) / 26;
        }
        return builder.ToString();
    }

    public static string CellName(int row, int column) =>
        ColumnName(column) + (row + 1).ToString(CultureInfo.InvariantCulture);

    public bool IsSingleCell => FirstRow == LastRow && FirstColumn == LastColumn;

    public override string ToString()
    {
        if (FirstRow == 0 && LastRow == MaxRow)
            return ColumnName(FirstColumn) + ":" + ColumnName(LastColumn);
        if (FirstColumn == 0 && LastColumn == MaxColumn)
            return (FirstRow + 1).ToString(CultureInfo.InvariantCulture) + ":" + (LastRow + 1).ToString(CultureInfo.InvariantCulture);
        return IsSingleCell
            ? CellName(FirstRow, FirstColumn)
            : CellName(FirstRow, FirstColumn) + ":" + CellName(LastRow, LastColumn);
    }

    public static string ToSqref(IEnumerable<XlsbCellRange> ranges) => string.Join(' ', ranges.Select(r => r.ToString()));
}
