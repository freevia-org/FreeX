using System.Text;
using FreeX.Core.Model;
using NPOI.POIFS.FileSystem;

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
    private const ushort FilePassSid = 0x002F;
    private const ushort EofSid = 0x000A;

    // Each linked workbook's address, sheet names and the values the file cached for it (SUPBOOK,
    // XCT and CRN in the workbook globals), so saving as .xlsx can give Excel the same values.
    private static void LoadExternalLinks(byte[] sourceBytes, Workbook workbook)
    {
        try
        {
            var globals = ReadWorkbookGlobals(sourceBytes);
            if (globals is null)
                return;

            ExternalLinkModel? link = null;
            ExternalCachedSheetModel? cachedSheet = null;
            foreach (var (sid, data) in globals)
            {
                switch (sid)
                {
                    case SupBookSid:
                        link = ReadExternalBook(data);
                        cachedSheet = null;
                        if (link is not null)
                            workbook.ExternalLinks.Add(link);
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
