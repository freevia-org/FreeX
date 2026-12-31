using System.Text;
using FreeX.Core.Model;
using NPOI.HSSF.Record.Aggregates;
using NPOI.HSSF.UserModel;
using NPOI.POIFS.FileSystem;
using NPOI.SS.Formula;
using NPOI.SS.Formula.PTG;

namespace FreeX.Core.IO;

public sealed partial class LegacyXlsFileAdapter
{
    // Marks a link read from an .xls: its SUPBOOK record is already in the file, so saving as .xls
    // leaves it to that record.
    internal const string XlsExternalBookPart = "xls:SUPBOOK";

    private const ushort SupBookSid = 0x01AE;
    private const ushort XctSid = 0x0059;
    private const ushort CrnSid = 0x005A;
    private const ushort ContinueSid = 0x003C;
    private const ushort ExternNameSid = 0x0023;
    private const ushort ExternSheetSid = 0x0017;
    private const ushort FilePassSid = 0x002F;
    private const ushort EofSid = 0x000A;

    // Each linked workbook's address, sheet names and the values the file cached for it (SUPBOOK,
    // XCT and CRN in the workbook globals), so saving as .xlsx can give Excel the same values.
    private static XlsLinkTable LoadExternalLinks(byte[] sourceBytes, Workbook workbook)
    {
        var table = new XlsLinkTable();
        try
        {
            var globals = ReadWorkbookGlobals(sourceBytes);
            if (globals is null)
                return table;

            ExternalLinkModel? link = null;
            ExternalCachedSheetModel? cachedSheet = null;
            List<string>? names = null;
            foreach (var (sid, data) in globals)
            {
                switch (sid)
                {
                    case SupBookSid:
                        link = ReadExternalBook(data);
                        cachedSheet = null;
                        names = [];
                        table.Books.Add((link is null ? 0 : workbook.ExternalLinks.Count + 1, names));
                        if (link is not null)
                            workbook.ExternalLinks.Add(link);
                        break;
                    case ExternNameSid when names is not null:
                        var externalName = ReadExternalName(data, link);
                        names.Add(externalName?.Name ?? "");
                        if (link is not null && externalName is not null)
                            link.DefinedNames.Add(externalName);
                        break;
                    case ExternSheetSid when data.Length >= 2:
                        var count = BitConverter.ToUInt16(data, 0);
                        for (var index = 0; index < count && 2 + index * 6 + 6 <= data.Length; index++)
                            table.ExternSheetBooks.Add(BitConverter.ToUInt16(data, 2 + index * 6));
                        break;
                    case XctSid when link is not null && data.Length >= 4:
                        var sheetIndex = BitConverter.ToInt16(data, 2);
                        cachedSheet = link.CachedSheetData.FirstOrDefault(sheet => sheet.SheetId == sheetIndex);
                        if (cachedSheet is null && sheetIndex >= 0 && sheetIndex < link.SheetNames.Count)
                        {
                            cachedSheet = new ExternalCachedSheetModel { SheetId = sheetIndex };
                            link.CachedSheetData.Add(cachedSheet);
                        }

                        break;
                    case CrnSid when cachedSheet is not null:
                        ReadCachedRow(data, cachedSheet);
                        break;
                }
            }
        }
        catch (Exception exception) when (exception is IOException or ArgumentException or IndexOutOfRangeException or InvalidOperationException or DecoderFallbackException)
        {
            // A link table that cannot be read leaves the links to the file's own records.
        }

        return table;
    }

    // The file's SUPBOOKs in order, each with the model's 1-based number for it (0 for the
    // workbook itself and add-ins) and its EXTERNNAMEs, and the SUPBOOK each EXTERNSHEET entry
    // points into: what a NameX token in a formula names.
    private sealed class XlsLinkTable
    {
        public List<(int LinkNumber, List<string> Names)> Books { get; } = [];

        public List<int> ExternSheetBooks { get; } = [];

        public bool HasLinkedNames => Books.Any(book => book.LinkNumber > 0 && book.Names.Count > 0);

        public (int LinkNumber, string Name)? FindLinkedName(int externSheetIndex, int nameIndex)
        {
            if (externSheetIndex < 0 || externSheetIndex >= ExternSheetBooks.Count)
                return null;

            var book = ExternSheetBooks[externSheetIndex];
            if (book >= Books.Count || Books[book].LinkNumber == 0 || nameIndex < 0 || nameIndex >= Books[book].Names.Count)
                return null;

            return (Books[book].LinkNumber, Books[book].Names[nameIndex]);
        }
    }

    // An EXTERNNAME of a linked workbook: its name, the sheet it belongs to, and what it refers
    // to when that is a cell or range of the linked workbook (#REF! for a name Excel could not
    // cache). OLE and DDE names give null.
    private static ExternalDefinedNameModel? ReadExternalName(byte[] data, ExternalLinkModel? link)
    {
        if (link is null || data.Length < 8)
            return null;

        var flags = BitConverter.ToUInt16(data, 0);
        if ((flags & 0x0018) != 0)
            return null;

        var sheet = BitConverter.ToUInt16(data, 2);
        var length = data[6];
        var wide = (data[7] & 0x01) != 0;
        var position = 8 + (wide ? length * 2 : length);
        if (position > data.Length)
            return null;

        var name = wide ? Encoding.Unicode.GetString(data, 8, length * 2) : Encoding.Latin1.GetString(data, 8, length);
        return new ExternalDefinedNameModel
        {
            Name = name,
            SheetId = sheet > 0 ? sheet - 1 : null,
            RefersTo = ReadExternalNameDefinition(data, position, link)
        };
    }

    // The definition of a linked workbook's name, as an .xlsx keeps it ('Sheet'!$A$1). In an
    // EXTERNNAME a 3-D reference names the linked workbook's sheets directly: the first and last
    // sheet, then the cells.
    private static string? ReadExternalNameDefinition(byte[] data, int position, ExternalLinkModel link)
    {
        if (position + 3 > data.Length)
            return null;

        var size = BitConverter.ToUInt16(data, position);
        var token = position + 2;
        if (size == 0 || token + size > data.Length)
            return null;

        switch (data[token])
        {
            case 0x1C when size >= 2 && data[token + 1] == 0x17:
                return "#REF!";
            case 0x3A or 0x5A or 0x7A when size >= 9:
                return SheetText(link, BitConverter.ToInt16(data, token + 1)) is { } sheet
                    ? sheet + "!" + CellText(BitConverter.ToUInt16(data, token + 5), BitConverter.ToUInt16(data, token + 7))
                    : null;
            case 0x3B or 0x5B or 0x7B when size >= 13:
                return SheetText(link, BitConverter.ToInt16(data, token + 1)) is { } areaSheet
                    ? areaSheet + "!" + CellText(BitConverter.ToUInt16(data, token + 5), BitConverter.ToUInt16(data, token + 9)) +
                      ":" + CellText(BitConverter.ToUInt16(data, token + 7), BitConverter.ToUInt16(data, token + 11))
                    : null;
            default:
                return null;
        }

        static string? SheetText(ExternalLinkModel link, int sheet) =>
            sheet >= 0 && sheet < link.SheetNames.Count ? "'" + link.SheetNames[sheet].Replace("'", "''") + "'" : null;

        static string CellText(int row, int column) =>
            "$" + ColumnLetters((column & 0x3FFF) + 1) + "$" + (row + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    private static string ColumnLetters(int column)
    {
        var letters = new StringBuilder();
        for (; column > 0; column = (column - 1) / 26)
            letters.Insert(0, (char)('A' + (column - 1) % 26));
        return letters.ToString();
    }

    // NPOI shows a name in a linked workbook as the bare name ("Total"), so the formula would
    // name a name of this workbook instead. Such formulas are shown as Excel's .xlsx keeps them:
    // [1]!Total, or '[1]Data2'!Local for a name that belongs to one of the linked sheets.
    private static void LoadLinkedWorkbookNameFormulas(HSSFWorkbook source, Workbook workbook, XlsLinkTable table)
    {
        if (!table.HasLinkedNames)
            return;

        var renderer = new LinkedNameRenderingWorkbook(HSSFEvaluationWorkbook.Create(source), table, workbook);
        for (var sheetIndex = 0; sheetIndex < source.NumberOfSheets && sheetIndex < workbook.Sheets.Count; sheetIndex++)
        {
            var sourceSheet = source.GetSheetAt(sheetIndex);
            var sheet = workbook.Sheets[sheetIndex];
            for (var rowIndex = sourceSheet.FirstRowNum; rowIndex <= sourceSheet.LastRowNum; rowIndex++)
            {
                if (sourceSheet.GetRow(rowIndex) is not { } row)
                    continue;

                foreach (var sourceCell in row.Cells)
                {
                    if (sourceCell is not HSSFCell { CellValueRecord: FormulaRecordAggregate formula } ||
                        !formula.FormulaTokens.Any(token => token is NameXPtg nameX && table.FindLinkedName(nameX.SheetRefIndex, nameX.NameIndex) is not null) ||
                        sheet.GetCell(ToModelIndex(sourceCell.RowIndex), ToModelIndex(sourceCell.ColumnIndex)) is not { HasFormula: true } cell)
                    {
                        continue;
                    }

                    // The same formula, spelled differently: the array fields the setter resets are kept.
                    var (mode, rows, columns) = (cell.ArrayMode, cell.LegacyArrayRows, cell.LegacyArrayCols);
                    cell.FormulaText = NormalizeFormula(FormulaRenderer.ToFormulaString(renderer, formula.FormulaTokens));
                    (cell.ArrayMode, cell.LegacyArrayRows, cell.LegacyArrayCols) = (mode, rows, columns);
                }
            }
        }
    }

    private sealed class LinkedNameRenderingWorkbook(IFormulaRenderingWorkbook inner, XlsLinkTable table, Workbook workbook) : IFormulaRenderingWorkbook
    {
        public ExternalSheet GetExternalSheet(int externSheetIndex) => inner.GetExternalSheet(externSheetIndex);

        public string GetSheetFirstNameByExternSheet(int externSheetIndex) => inner.GetSheetFirstNameByExternSheet(externSheetIndex);

        public string GetSheetLastNameByExternSheet(int externSheetIndex) => inner.GetSheetLastNameByExternSheet(externSheetIndex);

        public string GetNameText(NamePtg namePtg) => inner.GetNameText(namePtg);

        public string ResolveNameXText(NameXPtg nameX)
        {
            if (table.FindLinkedName(nameX.SheetRefIndex, nameX.NameIndex) is not { } linked)
                return inner.ResolveNameXText(nameX);

            var number = linked.LinkNumber.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var link = workbook.ExternalLinks[linked.LinkNumber - 1];
            var definition = link.DefinedNames.FirstOrDefault(name => string.Equals(name.Name, linked.Name, StringComparison.OrdinalIgnoreCase));
            return definition?.SheetId is { } sheet && sheet < link.SheetNames.Count
                ? "'[" + number + "]" + link.SheetNames[sheet].Replace("'", "''") + "'!" + linked.Name
                : "[" + number + "]!" + linked.Name;
        }
    }

    // The workbook globals' records, with CONTINUE records joined to the record before them, or
    // null for an encrypted file.
    private static List<(ushort Sid, byte[] Data)>? ReadWorkbookGlobals(byte[] sourceBytes)
    {
        var fileSystem = new POIFSFileSystem(new MemoryStream(sourceBytes, writable: false));
        var name = fileSystem.Root.HasEntry("Workbook") ? "Workbook" : fileSystem.Root.HasEntry("Book") ? "Book" : null;
        if (name is null)
            return null;

        byte[] stream;
        using (var input = fileSystem.CreateDocumentInputStream(name))
        using (var buffer = new MemoryStream())
        {
            input.CopyTo(buffer);
            stream = buffer.ToArray();
        }

        var records = new List<(ushort Sid, byte[] Data)>();
        var position = 0;
        while (position + 4 <= stream.Length)
        {
            var sid = BitConverter.ToUInt16(stream, position);
            var length = BitConverter.ToUInt16(stream, position + 2);
            if (position + 4 + length > stream.Length)
                break;

            var data = stream.AsSpan(position + 4, length).ToArray();
            position += 4 + length;
            if (sid == FilePassSid)
                return null;

            if (sid == ContinueSid && records.Count > 0)
            {
                var previous = records[^1];
                records[^1] = (previous.Sid, [.. previous.Data, .. data]);
                continue;
            }

            records.Add((sid, data));
            if (sid == EofSid)
                break;
        }

        return records;
    }

    // A SUPBOOK for another workbook: its sheet count, address and sheet names. The workbook's
    // own SUPBOOK and add-in function SUPBOOKs give null.
    private static ExternalLinkModel? ReadExternalBook(byte[] data)
    {
        if (data.Length < 4)
            return null;

        var sheetCount = BitConverter.ToUInt16(data, 0);
        var marker = BitConverter.ToUInt16(data, 2);
        if (marker is 0x0401 or 0x3A01)
            return null;

        var position = 2;
        var path = ReadBiffString(data, ref position);
        var target = DecodeBookPath(path);
        if (string.IsNullOrEmpty(target))
            return null;

        var link = new ExternalLinkModel
        {
            PackagePart = XlsExternalBookPart,
            TargetUri = target,
            TargetMode = "External"
        };
        for (var index = 0; index < sheetCount && position < data.Length; index++)
            link.SheetNames.Add(ReadBiffString(data, ref position));

        return link;
    }

    // An XLUnicodeString: a 16-bit length, a flags byte and the characters.
    private static string ReadBiffString(byte[] data, ref int position)
    {
        var length = BitConverter.ToUInt16(data, position);
        var wide = (data[position + 2] & 0x01) != 0;
        position += 3;
        var byteCount = wide ? length * 2 : length;
        var text = wide
            ? Encoding.Unicode.GetString(data, position, byteCount)
            : Encoding.Latin1.GetString(data, position, byteCount);
        position += byteCount;
        return text;
    }

    // MS-XLS VirtualPath: 0x01 starts an encoded path, in which 0x01 and a drive letter (or @ and a
    // server) is a volume, 0x02 the same volume's root, 0x03 a folder separator, 0x04 a parent
    // folder and 0x05 a web address preceded by its length.
    private static string? DecodeBookPath(string path)
    {
        if (path.Length == 0)
            return null;

        if (path[0] != '\u0001')
            return path;

        var result = new StringBuilder();
        for (var index = 1; index < path.Length; index++)
        {
            switch (path[index])
            {
                case '\u0001' when index + 1 < path.Length && path[index + 1] == '@':
                    result.Append(@"\\");
                    index++;
                    break;
                case '\u0001' when index + 1 < path.Length:
                    result.Append(path[index + 1]).Append(@":\");
                    index++;
                    break;
                case '\u0002':
                    result.Append('\\');
                    break;
                case '\u0003':
                    result.Append('\\');
                    break;
                case '\u0004':
                    result.Append(@"..\");
                    break;
                case '\u0005' when index + 1 < path.Length:
                    return path[(index + 2)..];
                case < '\u0009':
                    return null;
                default:
                    result.Append(path[index]);
                    break;
            }
        }

        return result.ToString();
    }

    // A CRN record: one row of cached values for the sheet the XCT before it chose.
    private static void ReadCachedRow(byte[] data, ExternalCachedSheetModel sheet)
    {
        if (data.Length < 4)
            return;

        var lastColumn = data[0];
        var firstColumn = data[1];
        var row = (uint)BitConverter.ToUInt16(data, 2) + 1;
        var position = 4;
        for (var column = firstColumn; column <= lastColumn && position < data.Length; column++)
        {
            var type = data[position++];
            ScalarValue? value;
            switch (type)
            {
                case 0x01:
                    value = new NumberValue(BitConverter.ToDouble(data, position));
                    position += 8;
                    break;
                case 0x02:
                    value = new TextValue(ReadBiffString(data, ref position));
                    break;
                case 0x04:
                    value = new BoolValue(data[position] != 0);
                    position += 8;
                    break;
                case 0x10:
                    value = ToErrorValue(data[position]);
                    position += 8;
                    break;
                default:
                    value = null;
                    position += 8;
                    break;
            }

            if (value is not null)
                sheet.Values[(row, (uint)column + 1)] = value;
        }
    }

    private static ErrorValue? ToErrorValue(byte code) => code switch
    {
        0x00 => new ErrorValue("#NULL!"),
        0x07 => new ErrorValue("#DIV/0!"),
        0x0F => new ErrorValue("#VALUE!"),
        0x17 => new ErrorValue("#REF!"),
        0x1D => new ErrorValue("#NAME?"),
        0x24 => new ErrorValue("#NUM!"),
        0x2A => new ErrorValue("#N/A"),
        _ => null
    };
}
