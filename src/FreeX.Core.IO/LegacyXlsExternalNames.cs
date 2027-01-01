using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using FreeX.Core.Model;
using NPOI.HSSF.Record;
using NPOI.HSSF.UserModel;

namespace FreeX.Core.IO;

/// <summary>
/// The EXTERNNAME records an .xls needs for the names in a workbook it links to, for a link that
/// came from an .xlsx or .xlsb file. A formula that uses one of those names ('Book.xlsx'!Total)
/// is written with a NameX token, which points at the linked workbook's EXTERNNAME list; without
/// the record the formula could only be saved as its value.
/// </summary>
internal static partial class LegacyXlsExternalNames
{
    private const BindingFlags Instance = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
    private const int MaxColumn = 255;
    private const int MaxRow = 65535;

    /// <summary>
    /// The records for the names of <paramref name="link"/>, in the order the file lists them;
    /// a name whose definition cannot be written in BIFF8 is left out, and so are formulas that use it.
    /// </summary>
    public static List<ExternalNameRecord> Create(ExternalLinkModel link)
    {
        var records = new List<ExternalNameRecord>();
        foreach (var name in link.DefinedNames)
        {
            if (name.Name.Length is 0 or > 255 || Definition(name.RefersTo, link.SheetNames) is not { } definition)
                continue;
            var scope = name.SheetId is { } sheet && sheet >= 0 && sheet < link.SheetNames.Count ? sheet + 1 : 0;
            if (Read(Body(name.Name, scope, definition)) is { } record)
                records.Add(record);
        }

        return records;
    }

    /// <summary>
    /// Adds <paramref name="names"/> to NPOI's link table entry for <paramref name="book"/>, so
    /// formulas can name them, and gives the workbook the EXTERNSHEET entry for the whole linked
    /// workbook (first sheet -2), through which Excel names them. False when NPOI's table is not
    /// as expected; the names are then not written.
    /// </summary>
    public static bool Register(HSSFWorkbook workbook, SupBookRecord book, IReadOnlyList<ExternalNameRecord> names)
    {
        var linkTable = typeof(NPOI.HSSF.Model.InternalWorkbook).GetField("linkTable", Instance)?.GetValue(workbook.Workbook);
        var blocks = linkTable?.GetType().GetField("_externalBookBlocks", Instance)?.GetValue(linkTable) as Array;
        var externSheet = linkTable?.GetType().GetField("_externSheetRecord", Instance)?.GetValue(linkTable) as ExternSheetRecord;
        if (blocks is null || externSheet is null)
            return false;

        for (var index = 0; index < blocks.Length; index++)
        {
            var block = blocks.GetValue(index);
            var blockType = block?.GetType();
            if (blockType?.GetMethod("GetExternalBookRecord", Instance)?.Invoke(block, null) != book)
                continue;
            // A block NPOI made for a workbook it linked has no list of names yet.
            if (blockType.GetField("_externalNameRecords", Instance) is not { } list ||
                list.FieldType != typeof(ExternalNameRecord[]))
            {
                return false;
            }

            var existing = list.GetValue(block) as ExternalNameRecord[] ?? [];
            list.SetValue(block, existing.Concat(names).ToArray());
            if (externSheet.GetRefIxForSheet(index, -2, -2) < 0)
                externSheet.AddRef(index, -2, -2);
            return true;
        }

        return false;
    }

    // A link's name "refers to" text, as the .xlsx stores it: #REF!, or a cell or range on one of
    // the linked workbook's sheets (='Data'!$A$1:$A$4).
    [GeneratedRegex(@"^=?(?:'((?:[^']|'')+)'|([^'!]+))!(\$?)([A-Za-z]{1,3})(\$?)(\d{1,7})(?::(\$?)([A-Za-z]{1,3})(\$?)(\d{1,7}))?$")]
    private static partial Regex SheetReference();

    // The name's definition as BIFF8 tokens: #REF! (PtgErr), a number (PtgNum), or a reference given by the linked
    // workbook's sheet index, as Excel writes it (PtgRef3d and PtgArea3d with first and last
    // sheet in place of an EXTERNSHEET index).
    private static byte[]? Definition(string? refersTo, IReadOnlyList<string> sheetNames)
    {
        var text = (refersTo ?? "").Trim();
        if (text is "#REF!" or "=#REF!")
            return [0x1C, 0x17];
        if (double.TryParse(text.TrimStart('='), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) &&
            double.IsFinite(number))
        {
            return [0x1F, .. BitConverter.GetBytes(number)];
        }

        var match = SheetReference().Match(text);
        if (!match.Success)
            return null;

        var sheetName = match.Groups[1].Success ? match.Groups[1].Value.Replace("''", "'", StringComparison.Ordinal) : match.Groups[2].Value;
        var sheet = -1;
        for (var index = 0; index < sheetNames.Count; index++)
        {
            if (string.Equals(sheetNames[index], sheetName, StringComparison.OrdinalIgnoreCase))
            {
                sheet = index;
                break;
            }
        }

        if (sheet < 0 ||
            Cell(match.Groups[3].Value, match.Groups[4].Value, match.Groups[5].Value, match.Groups[6].Value) is not { } first)
        {
            return null;
        }

        var bytes = new List<byte>();
        void Add(int value) => bytes.AddRange(BitConverter.GetBytes((ushort)value));
        if (!match.Groups[8].Success)
        {
            bytes.Add(0x3A);
            Add(sheet);
            Add(sheet);
            Add(first.Row);
            Add(first.Column);
            return [.. bytes];
        }

        if (Cell(match.Groups[7].Value, match.Groups[8].Value, match.Groups[9].Value, match.Groups[10].Value) is not { } last)
            return null;
        bytes.Add(0x3B);
        Add(sheet);
        Add(sheet);
        Add(first.Row);
        Add(last.Row);
        Add(first.Column);
        Add(last.Column);
        return [.. bytes];
    }

    // Row and column as BIFF8 stores them: the column's top bits say a relative row (0x8000) or
    // column (0x4000).
    private static (int Row, int Column)? Cell(string columnAbsolute, string column, string rowAbsolute, string row)
    {
        var columnIndex = 0;
        foreach (var letter in column.ToUpperInvariant())
            columnIndex = columnIndex * 26 + letter - 'A' + 1;
        columnIndex--;
        if (!int.TryParse(row, NumberStyles.None, CultureInfo.InvariantCulture, out var rowNumber) ||
            rowNumber < 1 || rowNumber - 1 > MaxRow || columnIndex > MaxColumn)
        {
            return null;
        }

        var flags = (rowAbsolute.Length == 0 ? 0x8000 : 0) | (columnAbsolute.Length == 0 ? 0x4000 : 0);
        return (rowNumber - 1, columnIndex | flags);
    }

    // EXTERNNAME as Excel writes one for a linked workbook's name: no option flags, the sheet
    // (1-based) of a name that belongs to one, the name, and its definition.
    private static byte[] Body(string name, int scope, byte[] definition)
    {
        var body = new List<byte>();
        void Add(int value) => body.AddRange(BitConverter.GetBytes((ushort)value));
        Add(0);
        Add(scope);
        Add(0);
        body.Add((byte)name.Length);
        var compressed = name.All(ch => ch <= 0xFF);
        body.Add(compressed ? (byte)0 : (byte)1);
        body.AddRange(compressed ? Encoding.Latin1.GetBytes(name) : Encoding.Unicode.GetBytes(name));
        Add(definition.Length);
        body.AddRange(definition);
        return [.. body];
    }

    private static ExternalNameRecord? Read(byte[] body)
    {
        var bytes = new byte[body.Length + 4];
        BitConverter.GetBytes(ExternalNameRecord.sid).CopyTo(bytes, 0);
        BitConverter.GetBytes((ushort)body.Length).CopyTo(bytes, 2);
        body.CopyTo(bytes, 4);
        try
        {
            var stream = new RecordInputStream(new MemoryStream(bytes));
            stream.NextRecord();
            return new ExternalNameRecord(stream);
        }
        catch (Exception exception) when (exception is NPOI.Util.RuntimeException or ArgumentException or IOException)
        {
            // Not written: formulas that use the name keep their values, with the save warning.
            return null;
        }
    }
}
