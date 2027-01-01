using System.Buffers.Binary;
using System.Text;
using NPOI.POIFS.FileSystem;

namespace FreeX.Core.IO;

/// <summary>
/// Rewrites an Excel 5.0/95 workbook (BIFF5/BIFF7) as an Excel 97-2003 one (BIFF8), record by
/// record, so the .xls reader loads its formulas, names, formatting and layout instead of values
/// only. The two formats share most records; those that differ are strings (BIFF5 stores them in
/// the file's code page, BIFF8 as Unicode), cell formats (XF), and formula tokens, whose cell and
/// sheet references are wider in BIFF8. What BIFF8 keeps in other records, or this converter does
/// not rewrite (charts, drawing objects, VBA modules, AutoFilter, pivot tables, scenarios), is left
/// out and counted, so the caller can name it. Notes are returned for the caller to put in the
/// model, since a BIFF8 note needs a drawing object.
/// </summary>
internal static class Biff5WorkbookConverter
{
    internal sealed record Note(int Sheet, int Row, int Col, string Text);

    internal sealed record Result(
        byte[] File,
        IReadOnlyList<Note> Notes,
        IReadOnlyDictionary<string, int> LeftOut,
        int FormulasAsValues,
        bool HasVbaProject);

    private const int Bof = 0x0809;
    private const int Eof = 0x000A;
    private const int Continue = 0x003C;

    private readonly record struct Rec(int Sid, byte[] Data);

    /// <summary>
    /// The workbook as BIFF8, or null when <paramref name="file"/> is not an unencrypted BIFF5 workbook.
    /// </summary>
    public static Result? TryConvert(byte[] file)
    {
        byte[] stream;
        bool hasVba;
        try
        {
            var fs = new POIFSFileSystem(new MemoryStream(file, writable: false));
            var name = fs.Root.HasEntry("Book") ? "Book" : fs.Root.HasEntry("Workbook") ? "Workbook" : null;
            if (name is null)
                return null;
            using var input = fs.CreateDocumentInputStream(name);
            using var buffer = new MemoryStream();
            input.CopyTo(buffer);
            stream = buffer.ToArray();
            hasVba = fs.Root.HasEntry("_VBA_PROJECT");
        }
        // A damaged or cut-off file makes NPOI throw almost anything (IndexOutOfRangeException for a
        // missing block, NullReferenceException): it is not a 95 workbook FreeX can convert.
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return null;
        }

        List<Rec> records;
        try
        {
            records = ReadRecords(stream);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return null;
        }
        if (records.Count == 0 || records[0].Sid != Bof || records[0].Data.Length < 4 ||
            BinaryPrimitives.ReadUInt16LittleEndian(records[0].Data) != 0x0500 ||
            records.Exists(record => record.Sid == 0x002F))
            return null;

        try
        {
            return new Converter(records, hasVba).Run();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return null;
        }
    }

    /// <summary>True when <paramref name="file"/> is an Excel 5.0/95 workbook (BIFF5).</summary>
    public static bool IsExcel95(byte[] file)
    {
        try
        {
            var fs = new POIFSFileSystem(new MemoryStream(file, writable: false));
            if (!fs.Root.HasEntry("Book") && !fs.Root.HasEntry("Workbook"))
                return false;
            using var input = fs.CreateDocumentInputStream(fs.Root.HasEntry("Book") ? "Book" : "Workbook");
            var header = new byte[6];
            return input.Read(header, 0, 6) == 6 &&
                   BinaryPrimitives.ReadUInt16LittleEndian(header) == Bof &&
                   BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(4)) == 0x0500;
        }
        // A damaged file is not one FreeX reads as Excel 95.
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return false;
        }
    }

    // Records with their CONTINUE records joined on: BIFF5 continues strings with no flag byte.
    private static List<Rec> ReadRecords(byte[] stream)
    {
        var records = new List<Rec>();
        var position = 0;
        while (position + 4 <= stream.Length)
        {
            var sid = BinaryPrimitives.ReadUInt16LittleEndian(stream.AsSpan(position));
            var length = BinaryPrimitives.ReadUInt16LittleEndian(stream.AsSpan(position + 2));
            if (position + 4 + length > stream.Length)
                break;
            var data = stream.AsSpan(position + 4, length).ToArray();
            position += 4 + length;
            if (sid == 0 && length == 0)
                break;
            if (sid == Continue && records.Count > 0)
                records[^1] = records[^1] with { Data = [.. records[^1].Data, .. data] };
            else
                records.Add(new Rec(sid, data));
        }
        return records;
    }

    private sealed class Converter(List<Rec> records, bool hasVba)
    {
        private Encoding _encoding = Encoding.GetEncoding(1252);
        private readonly Dictionary<string, int> _leftOut = new(StringComparer.Ordinal);
        private readonly List<Note> _notes = [];
        private readonly List<(int First, int Last)> _xti = [];
        private readonly List<(int Type, string? SheetName)> _externSheets = [];
        private readonly List<(string Name, int State, int Type)> _boundSheets = [];
        private int[] _sheetMap = [];
        private int _keptSheetCount;
        private int _formulasAsValues;
        private readonly int _xfCount = records.TakeWhile(record => record.Sid != Eof).Count(record => record.Sid == 0x00E0);

        private void LeaveOut(string what, int count = 1) =>
            _leftOut[what] = _leftOut.GetValueOrDefault(what) + count;

        public Result Run()
        {
            // The globals run from the first BOF to its EOF; each sheet follows as its own BOF..EOF.
            var globalsEnd = records.FindIndex(1, record => record.Sid == Eof);
            if (globalsEnd < 0)
                throw new InvalidDataException("The workbook globals have no end.");
            var globals = records.GetRange(1, globalsEnd - 1);

            if (globals.Find(record => record.Sid == 0x0042) is { Data.Length: >= 2 } codePage)
            {
                var page = BinaryPrimitives.ReadUInt16LittleEndian(codePage.Data);
                _encoding = page switch
                {
                    0x8000 => Encoding.GetEncoding(10000),
                    0x8001 or 1200 or 0 => Encoding.GetEncoding(1252),
                    _ => TryEncoding(page),
                };
            }

            foreach (var record in globals)
            {
                if (record.Sid == 0x0085)
                {
                    var data = record.Data;
                    _boundSheets.Add((ShortString(data, 6), data[4] & 0x03, data[5]));
                }
                else if (record.Sid == 0x0017)
                {
                    _externSheets.Add(ReadExternSheet(record.Data));
                }
            }

            var substreams = SplitSheets(globalsEnd + 1);
            _sheetMap = new int[_boundSheets.Count];
            for (var i = 0; i < _boundSheets.Count; i++)
            {
                var keep = _boundSheets[i].Type == 0 && i < substreams.Count && substreams[i].Kind == 0x0010;
                _sheetMap[i] = keep ? _keptSheetCount++ : -1;
                if (!keep)
                {
                    LeaveOut(_boundSheets[i].Type switch
                    {
                        2 => "chart sheets",
                        6 => "Visual Basic module sheets",
                        _ => "sheets of another kind",
                    });
                }
            }
            if (_keptSheetCount == 0)
                throw new InvalidDataException("The workbook has no worksheet.");

            // Sheets first, so every sheet reference a formula needs is known when the globals are written.
            var sheets = new List<byte[]>();
            for (var i = 0; i < _boundSheets.Count; i++)
            {
                if (_sheetMap[i] >= 0)
                    sheets.Add(ConvertSheet(substreams[i].Records, _sheetMap[i]));
            }
            var globalsBytes = ConvertGlobals(globals, sheets);

            using var output = new MemoryStream();
            output.Write(globalsBytes);
            foreach (var sheet in sheets)
                output.Write(sheet);

            var fs = new POIFSFileSystem();
            fs.CreateDocument(new MemoryStream(output.ToArray()), "Workbook");
            using var file = new MemoryStream();
            fs.WriteFileSystem(file);
            if (hasVba)
                LeaveOut("the VBA macro project");
            return new Result(file.ToArray(), _notes, _leftOut, _formulasAsValues, hasVba);
        }

        private static Encoding TryEncoding(int page)
        {
            try
            {
                return Encoding.GetEncoding(page);
            }
            catch (Exception exception) when (exception is ArgumentException or NotSupportedException)
            {
                return Encoding.GetEncoding(1252);
            }
        }

        private List<(int Kind, List<Rec> Records)> SplitSheets(int start)
        {
            var result = new List<(int Kind, List<Rec> Records)>();
            var index = start;
            while (index < records.Count)
            {
                if (records[index].Sid != Bof)
                {
                    index++;
                    continue;
                }
                var kind = records[index].Data.Length >= 4 ? BinaryPrimitives.ReadUInt16LittleEndian(records[index].Data.AsSpan(2)) : 0;
                var body = new List<Rec>();
                var depth = 0;
                index++;
                while (index < records.Count)
                {
                    var record = records[index++];
                    if (record.Sid == Bof)
                    {
                        // A chart embedded in the sheet: its own substream, inside the sheet's.
                        if (depth == 0)
                            LeaveOut("embedded charts");
                        depth++;
                        continue;
                    }
                    if (record.Sid == Eof)
                    {
                        if (depth == 0)
                            break;
                        depth--;
                        continue;
                    }
                    if (depth == 0)
                        body.Add(record);
                }
                result.Add((kind, body));
            }
            return result;
        }

        private (int Type, string? SheetName) ReadExternSheet(byte[] data)
        {
            if (data.Length < 2)
                return (0, null);
            var length = data[0];
            var type = data[1];
            var text = _encoding.GetString(data, 2, Math.Max(0, Math.Min(length - 1, data.Length - 2)));
            return (type, type == 0x03 ? text : null);
        }

        // ---- Globals ----

        private byte[] ConvertGlobals(List<Rec> globals, List<byte[]> sheets)
        {
            var output = new List<(int Sid, byte[] Data)>
            {
                (Bof, BofData(0x0005)),
                (0x00E1, [0xB0, 0x04]),
                (0x00C1, [0, 0]),
                (0x00E2, []),
                (0x005C, WriteAccess()),
                (0x0042, [0xB0, 0x04]),
                (0x013D, Enumerable.Range(1, _keptSheetCount).SelectMany(id => Le16(id)).ToArray()),
                // USESELFS, which BIFF5 does not have: no natural-language formulas, as Excel writes it.
                (0x0160, [0, 0]),
            };
            var boundSheetIndexes = new List<int>();
            var sheetIndex = 0;
            var nameRecords = globals.Where(record => record.Sid == 0x0018).ToList();
            var palette = globals.Find(record => record.Sid == 0x0092).Data;
            foreach (var record in globals)
            {
                switch (record.Sid)
                {
                    case 0x0019 or 0x0012 or 0x0013 or 0x003D or 0x0040 or 0x008D or 0x0022 or 0x000E or 0x00DA or
                        0x009C or 0x01B7:
                        output.Add((record.Sid, record.Data));
                        break;
                    case 0x0031:
                        output.Add((record.Sid, ConvertFont(record.Data)));
                        break;
                    case 0x041E:
                        output.Add((record.Sid, ConvertFormat(record.Data)));
                        break;
                    case 0x00E0:
                        output.Add((record.Sid, ConvertXf(record.Data)));
                        break;
                    case 0x0293:
                        output.Add((record.Sid, ConvertStyle(record.Data)));
                        break;
                    case 0x0085:
                        // The palette goes after the styles in BIFF8, where BIFF5 has it before the fonts.
                        if (palette is { } colors)
                        {
                            output.Add((0x0092, colors));
                            palette = null;
                        }
                        if (_sheetMap[sheetIndex] >= 0)
                        {
                            var (name, state, _) = _boundSheets[sheetIndex];
                            boundSheetIndexes.Add(output.Count);
                            output.Add((record.Sid, [0, 0, 0, 0, (byte)state, 0, .. ShortUnicode(name)]));
                        }
                        sheetIndex++;
                        break;
                    case 0x0016 or 0x0018 or 0x0017:
                        // Written after the sheets' records, where BIFF8 has them.
                        break;
                    case 0x00D3:
                        // OBPROJ: the VBA project is not carried (counted above).
                        break;
                    case 0x009D or 0x009E or 0x009B:
                        LeaveOut("AutoFilter");
                        break;
                }
            }
            // The names are converted first: they may add sheet references of their own.
            var names = nameRecords.Select(ConvertName).ToList();
            // COUNTRY follows the sheets in BIFF8: NPOI puts the records it adds after it, and
            // needs it there.
            output.Add((0x008C, records.Find(record => record.Sid == 0x008C).Data is { Length: 4 } country ? country : [1, 0, 1, 0]));
            AddLinks(output);
            foreach (var name in names)
                output.Add((0x0018, name));
            if (_richStrings.Count > 0)
                output.Add((0x00FC, SharedStrings()));
            output.Add((Eof, []));

            // The BOUNDSHEET offsets: where each sheet's BOF starts in the stream.
            var globalsLength = output.Sum(record => 4 + record.Data.Length);
            var offset = globalsLength;
            for (var i = 0; i < boundSheetIndexes.Count; i++)
            {
                BinaryPrimitives.WriteInt32LittleEndian(output[boundSheetIndexes[i]].Data, offset);
                offset += sheets[i].Length;
            }
            return Serialize(output);
        }

        private void AddLinks(List<(int Sid, byte[] Data)> output)
        {
            if (_xti.Count == 0)
                return;
            // One SUPBOOK for this workbook, then the sheet references formulas use.
            output.Add((0x01AE, [.. Le16(_keptSheetCount), 0x01, 0x04]));
            var externSheet = new List<byte>(Le16(_xti.Count));
            foreach (var (first, last) in _xti)
                externSheet.AddRange([0, 0, .. Le16(first), .. Le16(last)]);
            output.Add((0x0017, externSheet.ToArray()));
        }

        private static byte[] WriteAccess()
        {
            // No user name, padded as Excel pads it.
            var data = new byte[112];
            data[0] = 1;
            data[3] = 0x20;
            for (var i = 4; i < data.Length; i++)
                data[i] = 0x20;
            return data;
        }

        private static byte[] BofData(int kind) =>
            [0x00, 0x06, .. Le16(kind), 0xBB, 0x0D, 0xCC, 0x07, 0xC1, 0x00, 0x01, 0x00, 0x06, 0x00, 0x00, 0x00];

        private byte[] ConvertFont(byte[] data)
        {
            var length = data[14];
            return [.. data.AsSpan(0, 14), .. ShortUnicode(_encoding.GetString(data, 15, Math.Min(length, data.Length - 15)))];
        }

        private byte[] ConvertFormat(byte[] data)
        {
            var length = data[2];
            return [.. data.AsSpan(0, 2), .. LongUnicode(_encoding.GetString(data, 3, Math.Min(length, data.Length - 3)))];
        }

        private byte[] ConvertStyle(byte[] data)
        {
            if ((data[1] & 0x80) != 0 || data.Length < 3)
                return data;
            var length = data[2];
            return [.. data.AsSpan(0, 2), .. LongUnicode(_encoding.GetString(data, 3, Math.Min(length, data.Length - 3)))];
        }

        // BIFF5 XF (16 bytes) to BIFF8 XF (20 bytes): the same settings, laid out anew.
        private static byte[] ConvertXf(byte[] data)
        {
            var output = new byte[20];
            data.AsSpan(0, 6).CopyTo(output);
            var alignment = data[6];
            var orientationAndUsed = data[7];
            var fill = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(8));
            var borders = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(12));

            output[6] = alignment;
            output[7] = (orientationAndUsed & 0x03) switch
            {
                1 => 255, // stacked
                2 => 90,  // turned 90° counter-clockwise
                3 => 180, // turned 90° clockwise
                _ => 0,
            };
            output[8] = 0;
            output[9] = (byte)(orientationAndUsed & 0xFC);

            var foreColor = fill & 0x7F;
            var backColor = (fill >> 7) & 0x7F;
            var pattern = (fill >> 16) & 0x3F;
            var bottomStyle = (fill >> 22) & 0x07;
            var bottomColor = (fill >> 25) & 0x7F;
            var topStyle = borders & 0x07;
            var leftStyle = (borders >> 3) & 0x07;
            var rightStyle = (borders >> 6) & 0x07;
            var topColor = (borders >> 9) & 0x7F;
            var leftColor = (borders >> 16) & 0x7F;
            var rightColor = (borders >> 23) & 0x7F;

            var sides = leftStyle | (rightStyle << 4) | (topStyle << 8) | (bottomStyle << 12) |
                        (leftColor << 16) | (rightColor << 23);
            BinaryPrimitives.WriteUInt32LittleEndian(output.AsSpan(10), sides);
            var more = topColor | (bottomColor << 7) | (pattern << 26);
            BinaryPrimitives.WriteUInt32LittleEndian(output.AsSpan(14), more);
            BinaryPrimitives.WriteUInt16LittleEndian(output.AsSpan(18), (ushort)(foreColor | (backColor << 7)));
            return output;
        }

        private byte[] ConvertName(Rec record)
        {
            var data = record.Data;
            var options = BinaryPrimitives.ReadUInt16LittleEndian(data);
            var shortcut = data[2];
            var nameLength = data[3];
            var formulaLength = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(4));
            var itab = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(8));
            var nameStart = 14;
            var isBuiltIn = (options & 0x0020) != 0;
            var nameText = isBuiltIn
                ? ((char)data[nameStart]).ToString()
                : _encoding.GetString(data, nameStart, nameLength);
            var formulaStart = nameStart + nameLength;
            var formula = ConvertFormula(data.AsSpan(formulaStart, formulaLength), data.AsSpan(formulaStart + formulaLength), shared: false);

            var sheet = itab > 0 && itab - 1 < _sheetMap.Length ? _sheetMap[itab - 1] + 1 : 0;
            if (formula is null)
            {
                formula = new Formula([], []);
                LeaveOut("names whose formula could not be read");
            }

            var nameBytes = isBuiltIn ? [0, data[nameStart]] : ShortUnicode(nameText)[1..];
            var output = new List<byte>();
            output.AddRange(Le16(options));
            output.Add(shortcut);
            output.Add((byte)(isBuiltIn ? 1 : nameText.Length));
            output.AddRange(Le16(formula.Value.Tokens.Length));
            output.AddRange(Le16(0));
            output.AddRange(Le16(Math.Max(sheet, 0)));
            output.AddRange([0, 0, 0, 0]);
            output.AddRange(nameBytes);
            output.AddRange(formula.Value.Tokens);
            output.AddRange(formula.Value.Extra);
            return output.ToArray();
        }

        // ---- Sheets ----

        private byte[] ConvertSheet(List<Rec> sheet, int newIndex)
        {
            var output = new List<(int Sid, byte[] Data)> { (Bof, BofData(0x0010)) };
            var skipString = false;
            // The cells of a shared or array formula this converter cannot rewrite point at a record
            // it leaves out, which Excel refuses: they keep their values instead.
            var unconverted = new HashSet<(int Row, int Col)>();
            foreach (var record in sheet)
            {
                var (start, row, col) = record.Sid switch
                {
                    0x04BC when record.Data.Length >= 10 => (8, (int)BinaryPrimitives.ReadUInt16LittleEndian(record.Data), (int)record.Data[4]),
                    0x0221 when record.Data.Length >= 14 => (12, BinaryPrimitives.ReadUInt16LittleEndian(record.Data), record.Data[4]),
                    _ => (-1, 0, 0),
                };
                if (start < 0)
                    continue;
                var length = Math.Min(BinaryPrimitives.ReadUInt16LittleEndian(record.Data.AsSpan(start)), record.Data.Length - start - 2);
                if (ConvertFormula(record.Data.AsSpan(start + 2, length), record.Data.AsSpan(start + 2 + length), shared: record.Sid == 0x04BC) is null)
                    unconverted.Add((row, col));
            }
            for (var i = 0; i < sheet.Count; i++)
            {
                var record = sheet[i];
                var data = record.Data;
                switch (record.Sid)
                {
                    // The same in BIFF5 and BIFF8.
                    case 0x0203 or 0x027E or 0x00BD or 0x0201 or 0x00BE or 0x0205 or 0x0225 or
                        0x0082 or 0x0080 or 0x0081 or 0x0083 or 0x0084 or 0x0026 or 0x0027 or 0x0028 or
                        0x0029 or 0x002A or 0x002B or 0x000D or 0x000C or 0x000F or 0x0011 or 0x0010 or 0x005F or
                        0x0012 or 0x0013 or 0x0063 or 0x00DD or 0x0041 or 0x001D or 0x00A0 or 0x0236:
                        output.Add((record.Sid, data));
                        break;
                    case 0x00A1:
                        output.Add((record.Sid, data.Length >= 34 ? data[..34] : [.. data, .. new byte[34 - data.Length]]));
                        break;
                    case 0x0055:
                        // STANDARDWIDTH goes with DEFCOLWIDTH, before the columns: Excel 95 writes it
                        // after the cells, where a BIFF8 reader applies it over every column width.
                        if (sheet.Find(other => other.Sid == 0x0099) is { Data.Length: 2 } standardWidth)
                            output.Add((0x0099, standardWidth.Data));
                        output.Add((record.Sid, data));
                        break;
                    case 0x0099:
                        if (!sheet.Exists(other => other.Sid == 0x0055))
                            output.Add((record.Sid, data));
                        break;
                    case 0x0208:
                        output.Add((record.Sid, ConvertRow(data)));
                        break;
                    case 0x007D:
                        output.Add((record.Sid, data.Length >= 12 ? data[..12] : [.. data, .. new byte[12 - data.Length]]));
                        break;
                    case 0x0200:
                        output.Add((record.Sid, [
                            .. Le32(BinaryPrimitives.ReadUInt16LittleEndian(data)),
                            .. Le32(BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(2))),
                            .. data.AsSpan(4, 4), 0, 0,
                        ]));
                        break;
                    case 0x023E:
                        // BIFF5 gives the gridline color as RGB, BIFF8 as a palette index: the
                        // default (64) it is, as Excel converts it.
                        output.Add((record.Sid, [.. data.AsSpan(0, Math.Min(6, data.Length)), .. new byte[6 - Math.Min(6, data.Length)], 64, 0, .. new byte[10]]));
                        break;
                    case 0x0014 or 0x0015:
                        output.Add((record.Sid, data.Length == 0 ? [] : LongUnicode(_encoding.GetString(data, 1, Math.Min(data[0], data.Length - 1)))));
                        break;
                    case 0x001B or 0x001A:
                        output.Add((record.Sid, ConvertPageBreaks(data, record.Sid == 0x001B)));
                        break;
                    case 0x0204:
                    {
                        var length = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(6));
                        output.Add((0x0204, [.. data.AsSpan(0, 6), .. LongUnicode(_encoding.GetString(data, 8, Math.Min(length, data.Length - 8)))]));
                        break;
                    }
                    case 0x00D6:
                        output.Add(ConvertRichString(data));
                        break;
                    case 0x0207:
                    {
                        // The text a formula showed: left out when the formula became that text.
                        if (skipString)
                        {
                            skipString = false;
                            break;
                        }
                        var length = BinaryPrimitives.ReadUInt16LittleEndian(data);
                        output.Add((0x0207, LongUnicode(_encoding.GetString(data, 2, Math.Min(length, data.Length - 2)))));
                        break;
                    }
                    case 0x0006:
                        skipString = !ConvertFormulaRecord(data, i + 1 < sheet.Count && sheet[i + 1].Sid == 0x0207 ? sheet[i + 1].Data : null, output, unconverted);
                        break;
                    case 0x0221:
                    {
                        var formulaLength = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(12));
                        if (ConvertFormula(data.AsSpan(14, formulaLength), data.AsSpan(14 + formulaLength), shared: false) is { } array)
                            output.Add((0x0221, [.. data.AsSpan(0, 12), .. Le16(array.Tokens.Length), .. array.Tokens, .. array.Extra]));
                        break;
                    }
                    case 0x04BC:
                    {
                        var formulaLength = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(8));
                        if (ConvertFormula(data.AsSpan(10, formulaLength), data.AsSpan(10 + formulaLength), shared: true) is { } shared)
                            // Byte 6 is reserved in BIFF8, where Excel refuses the file unless it is zero.
                            output.Add((0x04BC, [.. data.AsSpan(0, 6), 0, data[7], .. Le16(shared.Tokens.Length), .. shared.Tokens, .. shared.Extra]));
                        break;
                    }
                    case 0x001C:
                        ReadNote(sheet, ref i, newIndex);
                        break;
                    case 0x005D or 0x007F:
                        LeaveOut("drawing objects, pictures and controls");
                        break;
                    case 0x009D or 0x009E or 0x009B:
                        LeaveOut("AutoFilter");
                        break;
                    case 0x00B0:
                        LeaveOut("pivot tables");
                        break;
                    case 0x00AF:
                        LeaveOut("scenarios");
                        break;
                }
            }
            output.Add((Eof, []));
            return Serialize(output);
        }

        // BIFF5 keeps whatever was in memory in a row's format word unless the row has a format
        // (fGhostDirty); BIFF8 reads it as the format and row flags, and Excel refuses the file or
        // stops when the format is not there.
        private byte[] ConvertRow(byte[] data)
        {
            if (data.Length < 16)
                return [.. data, .. new byte[16 - data.Length]];
            var row = data.ToArray();
            var flags = BinaryPrimitives.ReadUInt16LittleEndian(row.AsSpan(12));
            var format = BinaryPrimitives.ReadUInt16LittleEndian(row.AsSpan(14)) & 0x0FFF;
            var ghostDirty = (flags & 0x0080) != 0 && format < _xfCount;
            row[8] = row[9] = 0; // reserved in BIFF8
            BinaryPrimitives.WriteUInt16LittleEndian(row.AsSpan(12), (ushort)((flags & 0x00F7 & (ghostDirty ? 0xFF : 0x7F)) | 0x0100));
            BinaryPrimitives.WriteUInt16LittleEndian(row.AsSpan(14), (ushort)(ghostDirty ? format : 0));
            return row;
        }

        // ---- Rich text ----

        // Text with font runs: BIFF8 keeps the runs with the shared string (LABELSST), not the cell.
        private readonly List<(string Text, List<(int At, int Font)> Runs)> _richStrings = [];
        private int _sharedStringsLength = 8;

        private (int Sid, byte[] Data) ConvertRichString(byte[] data)
        {
            var length = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(6));
            var text = _encoding.GetString(data, 8, Math.Min(length, data.Length - 8));
            var runs = new List<(int At, int Font)>();
            var at = 8 + length;
            if (at < data.Length)
            {
                var count = data[at];
                for (var i = 0; i < count && at + 3 + 2 * i <= data.Length; i++)
                    runs.Add((data[at + 1 + 2 * i], data[at + 2 + 2 * i]));
            }

            // Kept in one SST record with no CONTINUE, whose strings would need splitting with care.
            var size = RichStringBytes(text, runs).Length;
            if (runs.Count == 0 || _sharedStringsLength + size > 8224)
                return (0x0204, [.. data.AsSpan(0, 6), .. LongUnicode(text)]);
            _sharedStringsLength += size;
            _richStrings.Add((text, runs));
            return (0x00FD, [.. data.AsSpan(0, 6), .. Le32(_richStrings.Count - 1)]);
        }

        private static byte[] RichStringBytes(string text, List<(int At, int Font)> runs)
        {
            var (flags, chars) = Characters(text);
            return
            [
                .. Le16(text.Length), (byte)(flags | 0x08), .. Le16(runs.Count), .. chars,
                .. runs.SelectMany(run => Le16(run.At).Concat(Le16(run.Font))),
            ];
        }

        private byte[] SharedStrings() =>
        [
            .. Le32(_richStrings.Count), .. Le32(_richStrings.Count),
            .. _richStrings.SelectMany(item => RichStringBytes(item.Text, item.Runs)),
        ];

        private static byte[] ConvertPageBreaks(byte[] data, bool rows)
        {
            var count = BinaryPrimitives.ReadUInt16LittleEndian(data);
            var output = new List<byte>(Le16(count));
            for (var i = 0; i < count && 2 + i * 2 + 2 <= data.Length; i++)
            {
                var at = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(2 + i * 2));
                output.AddRange([.. Le16(at), 0, 0, .. Le16(rows ? 255 : 65535)]);
            }
            return output.ToArray();
        }

        private void ReadNote(List<Rec> sheet, ref int i, int newIndex)
        {
            var data = sheet[i].Data;
            var row = BinaryPrimitives.ReadUInt16LittleEndian(data);
            if (row == 0xFFFF)
                return;
            var col = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(2));
            var total = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(4));
            var text = new StringBuilder(_encoding.GetString(data, 6, Math.Min(total, data.Length - 6)));
            // A long note goes on in NOTE records whose row is 0xFFFF.
            while (text.Length < total && i + 1 < sheet.Count && sheet[i + 1].Sid == 0x001C &&
                   BinaryPrimitives.ReadUInt16LittleEndian(sheet[i + 1].Data) == 0xFFFF)
            {
                var next = sheet[++i].Data;
                var length = BinaryPrimitives.ReadUInt16LittleEndian(next.AsSpan(4));
                text.Append(_encoding.GetString(next, 6, Math.Min(length, next.Length - 6)));
            }
            _notes.Add(new Note(newIndex, row, col, text.ToString().Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n')));
        }

        // Returns whether the record stays a formula.
        private bool ConvertFormulaRecord(byte[] data, byte[]? stringResult, List<(int Sid, byte[] Data)> output,
            IReadOnlySet<(int Row, int Col)> unconverted)
        {
            var formulaLength = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(20));
            var inUnconverted = formulaLength == 5 && data.Length >= 27 && data[22] == 0x01 &&
                                unconverted.Contains((BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(23)), BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(25))));
            var converted = inUnconverted ? null : ConvertFormula(data.AsSpan(22, Math.Min(formulaLength, data.Length - 22)),
                data.AsSpan(Math.Min(22 + formulaLength, data.Length)), shared: false);
            if (converted is { } formula)
            {
                output.Add((0x0006, [.. data.AsSpan(0, 20), .. Le16(formula.Tokens.Length), .. formula.Tokens, .. formula.Extra]));
                return true;
            }

            // A formula this converter cannot rewrite keeps the value it showed.
            _formulasAsValues++;
            var cell = data.AsSpan(0, 6);
            var result = data.AsSpan(6, 8);
            if (BinaryPrimitives.ReadUInt16LittleEndian(result[6..]) != 0xFFFF)
            {
                output.Add((0x0203, [.. cell, .. result]));
                return false;
            }
            switch (result[0])
            {
                case 0:
                    var text = stringResult is { Length: >= 2 }
                        ? _encoding.GetString(stringResult, 2, Math.Min(BinaryPrimitives.ReadUInt16LittleEndian(stringResult), stringResult.Length - 2))
                        : "";
                    output.Add((0x0204, [.. cell, .. LongUnicode(text)]));
                    break;
                case 1:
                    output.Add((0x0205, [.. cell, result[2], 0]));
                    break;
                case 2:
                    output.Add((0x0205, [.. cell, result[2], 1]));
                    break;
                default:
                    output.Add((0x0201, cell.ToArray()));
                    break;
            }
            return false;
        }

        // ---- Formulas ----

        private readonly record struct Formula(byte[] Tokens, byte[] Extra);

        private readonly record struct Token(int OldStart, int OldLength, byte[] Bytes, int Kind);

        private const int PlainToken = 0;
        private const int AttrIf = 1;
        private const int AttrSkip = 2;
        private const int AttrChoose = 3;
        private const int ArrayToken = 4;

        // Null for a formula this converter cannot rewrite, or whose bytes do not hold together.
        private Formula? ConvertFormula(ReadOnlySpan<byte> rgce, ReadOnlySpan<byte> extra, bool shared)
        {
            try
            {
                return ConvertTokens(rgce, extra, shared);
            }
            catch (Exception exception) when (exception is ArgumentOutOfRangeException or IndexOutOfRangeException or InvalidDataException)
            {
                return null;
            }
        }

        private Formula? ConvertTokens(ReadOnlySpan<byte> rgce, ReadOnlySpan<byte> extra, bool shared)
        {
            var tokens = new List<Token>();
            var arrays = 0;
            var p = 0;
            while (p < rgce.Length)
            {
                var start = p;
                var ptg = rgce[p++];
                var type = ptg < 0x20 ? ptg : (ptg & 0x1F) | 0x20;
                byte[] bytes;
                var kind = PlainToken;
                switch (type)
                {
                    case 0x01 or 0x02:
                        bytes = rgce.Slice(start, 5).ToArray();
                        p = start + 5;
                        break;
                    case >= 0x03 and <= 0x16:
                        bytes = [ptg];
                        break;
                    case 0x17:
                    {
                        var length = rgce[p];
                        var text = _encoding.GetString(rgce.Slice(p + 1, length));
                        bytes = [ptg, .. ShortUnicode(text)];
                        p += 1 + length;
                        break;
                    }
                    case 0x19:
                    {
                        var options = rgce[p];
                        if ((options & 0x04) != 0)
                        {
                            var count = BinaryPrimitives.ReadUInt16LittleEndian(rgce[(p + 1)..]);
                            var size = 4 + 2 * (count + 1);
                            bytes = rgce.Slice(start, size).ToArray();
                            p = start + size;
                            kind = AttrChoose;
                        }
                        else
                        {
                            bytes = rgce.Slice(start, 4).ToArray();
                            p = start + 4;
                            kind = (options & 0x02) != 0 ? AttrIf : (options & 0x08) != 0 ? AttrSkip : PlainToken;
                        }
                        break;
                    }
                    case 0x1C or 0x1D:
                        bytes = rgce.Slice(start, 2).ToArray();
                        p = start + 2;
                        break;
                    case 0x1E:
                        bytes = rgce.Slice(start, 3).ToArray();
                        p = start + 3;
                        break;
                    case 0x1F:
                        bytes = rgce.Slice(start, 9).ToArray();
                        p = start + 9;
                        break;
                    case 0x20:
                        bytes = [ptg, 0, 0, 0, 0, 0, 0, 0];
                        p = start + 8;
                        kind = ArrayToken;
                        arrays++;
                        break;
                    case 0x21:
                        bytes = rgce.Slice(start, 3).ToArray();
                        p = start + 3;
                        break;
                    case 0x22:
                        bytes = rgce.Slice(start, 4).ToArray();
                        p = start + 4;
                        break;
                    case 0x23:
                        bytes = [ptg, rgce[p], rgce[p + 1], 0, 0];
                        p = start + 15;
                        break;
                    case 0x24 or 0x2A or 0x2C:
                        bytes = [ptg, .. Ref(rgce.Slice(p, 3), relative: type == 0x2C || shared)];
                        p = start + 4;
                        break;
                    case 0x25 or 0x2B or 0x2D:
                        bytes = [ptg, .. Area(rgce.Slice(p, 6), relative: type == 0x2D || shared)];
                        p = start + 7;
                        break;
                    case 0x26 or 0x27 or 0x28 or 0x29 or 0x2E or 0x2F:
                        // The memory tokens come with extra data after the formula that this converter
                        // does not rewrite; the formula keeps its value.
                        return null;
                    case 0x3A or 0x3C:
                    {
                        if (SheetReference(rgce.Slice(p, 14)) is not { } ixti)
                            return null;
                        var reference = Ref(rgce.Slice(p + 14, 3), relative: shared);
                        bytes = [ptg, .. Le16(ixti), .. reference];
                        p = start + 18;
                        break;
                    }
                    case 0x3B or 0x3D:
                    {
                        if (SheetReference(rgce.Slice(p, 14)) is not { } ixti)
                            return null;
                        var area = Area(rgce.Slice(p + 14, 6), relative: shared);
                        bytes = [ptg, .. Le16(ixti), .. area];
                        p = start + 21;
                        break;
                    }
                    default:
                        // Add-in and external names (ptgNameX) and anything else: not rewritten.
                        return null;
                }
                if (p > rgce.Length)
                    return null;
                tokens.Add(new Token(start, p - start, bytes, kind));
            }

            FixJumps(tokens, rgce.Length);
            var converted = tokens.SelectMany(token => token.Bytes).ToArray();
            var extraBytes = arrays > 0 ? ConvertArrays(extra, arrays) : [];
            return extraBytes is null ? null : new Formula(converted, extraBytes);
        }

        // BIFF5 cell reference: row word (bits 0-13 row, bit 14 column relative, bit 15 row relative)
        // and a column byte. BIFF8 keeps the row word whole and puts the flags on a column word.
        private static byte[] Ref(ReadOnlySpan<byte> data, bool relative)
        {
            var rowWord = BinaryPrimitives.ReadUInt16LittleEndian(data);
            var column = data[2];
            return [.. Le16(Row(rowWord, relative)), .. Le16(column | (rowWord & 0xC000))];
        }

        private static byte[] Area(ReadOnlySpan<byte> data, bool relative)
        {
            var firstRow = BinaryPrimitives.ReadUInt16LittleEndian(data);
            var lastRow = BinaryPrimitives.ReadUInt16LittleEndian(data[2..]);
            // Whole columns: BIFF5's last row is 16384, BIFF8's 65536, as Excel converts them.
            var wholeColumns = !relative && (firstRow & 0x3FFF) == 0 && (lastRow & 0x3FFF) == 0x3FFF;
            return
            [
                .. Le16(Row(firstRow, relative)), .. Le16(wholeColumns ? 0xFFFF : Row(lastRow, relative)),
                .. Le16(data[4] | (firstRow & 0xC000)), .. Le16(data[5] | (lastRow & 0xC000)),
            ];
        }

        // A relative row in a shared formula is a signed 14-bit offset in BIFF5, 16-bit in BIFF8.
        private static int Row(int rowWord, bool relative)
        {
            var row = rowWord & 0x3FFF;
            if (relative && (rowWord & 0x8000) != 0 && (row & 0x2000) != 0)
                row |= 0xC000;
            return row;
        }

        // BIFF5 3-D reference header: ixals (EXTERNSHEET index, negative for this workbook), 8
        // reserved bytes, first and last sheet index. Returns the BIFF8 EXTERNSHEET index.
        private int? SheetReference(ReadOnlySpan<byte> data)
        {
            var ixals = BinaryPrimitives.ReadInt16LittleEndian(data);
            var first = BinaryPrimitives.ReadUInt16LittleEndian(data[10..]);
            var last = BinaryPrimitives.ReadUInt16LittleEndian(data[12..]);
            if (ixals > 0)
            {
                // A reference through EXTERNSHEET: to this workbook's sheet by name, or to another file.
                if (ixals - 1 >= _externSheets.Count || _externSheets[ixals - 1] is not { Type: 0x03, SheetName: { } name })
                    return null;
                var index = _boundSheets.FindIndex(sheet => string.Equals(sheet.Name, name, StringComparison.OrdinalIgnoreCase));
                if (index < 0)
                    return null;
                first = last = (ushort)index;
            }
            if (first >= _sheetMap.Length || last >= _sheetMap.Length || _sheetMap[first] < 0 || _sheetMap[last] < 0)
                return null;
            var xti = (_sheetMap[first], _sheetMap[last]);
            var existing = _xti.IndexOf(xti);
            if (existing >= 0)
                return existing;
            _xti.Add(xti);
            return _xti.Count - 1;
        }

        // The jump distances of IF, CHOOSE and their skips count bytes, which change size.
        private static void FixJumps(List<Token> tokens, int oldLength)
        {
            var newStart = new Dictionary<int, int>();
            var position = 0;
            foreach (var token in tokens)
            {
                newStart[token.OldStart] = position;
                position += token.Bytes.Length;
            }
            newStart[oldLength] = position;

            int Map(int oldPosition) =>
                newStart.TryGetValue(oldPosition, out var mapped) ? mapped : throw new InvalidDataException("A jump lands inside a token.");

            foreach (var token in tokens)
            {
                var oldEnd = token.OldStart + token.OldLength;
                var newEnd = newStart[token.OldStart] + token.Bytes.Length;
                switch (token.Kind)
                {
                    case AttrIf:
                    {
                        var distance = BinaryPrimitives.ReadUInt16LittleEndian(token.Bytes.AsSpan(2));
                        BinaryPrimitives.WriteUInt16LittleEndian(token.Bytes.AsSpan(2), (ushort)(Map(oldEnd + distance) - newEnd));
                        break;
                    }
                    case AttrSkip:
                    {
                        var distance = BinaryPrimitives.ReadUInt16LittleEndian(token.Bytes.AsSpan(2));
                        BinaryPrimitives.WriteUInt16LittleEndian(token.Bytes.AsSpan(2), (ushort)(Map(oldEnd + distance + 1) - newEnd - 1));
                        break;
                    }
                    case AttrChoose:
                    {
                        var count = BinaryPrimitives.ReadUInt16LittleEndian(token.Bytes.AsSpan(2));
                        var oldTable = token.OldStart + 4;
                        var newTable = newStart[token.OldStart] + 4;
                        for (var i = 0; i <= count; i++)
                        {
                            var offset = BinaryPrimitives.ReadUInt16LittleEndian(token.Bytes.AsSpan(4 + 2 * i));
                            BinaryPrimitives.WriteUInt16LittleEndian(token.Bytes.AsSpan(4 + 2 * i), (ushort)(Map(oldTable + offset) - newTable));
                        }
                        break;
                    }
                }
            }
        }

        // Array constants follow the formula. BIFF5 gives the column and row counts, BIFF8 each count
        // less one; BIFF5 strings have an 8-bit length, BIFF8 a 16-bit one.
        private byte[]? ConvertArrays(ReadOnlySpan<byte> extra, int count)
        {
            var output = new List<byte>();
            var p = 0;
            for (var a = 0; a < count; a++)
            {
                if (p + 3 > extra.Length)
                    return null;
                var columns = extra[p] == 0 ? 256 : extra[p];
                var rows = BinaryPrimitives.ReadUInt16LittleEndian(extra[(p + 1)..]);
                if (rows == 0)
                    return null;
                output.Add((byte)(columns - 1));
                output.AddRange(Le16(rows - 1));
                p += 3;
                for (var i = 0; i < columns * rows; i++)
                {
                    var type = extra[p++];
                    output.Add(type);
                    if (type == 0x02)
                    {
                        var length = extra[p];
                        output.AddRange(LongUnicode(_encoding.GetString(extra.Slice(p + 1, length))));
                        p += 1 + length;
                    }
                    else
                    {
                        output.AddRange(extra.Slice(p, 8).ToArray());
                        p += 8;
                    }
                }
            }
            return output.ToArray();
        }

        private string ShortString(byte[] data, int at) =>
            _encoding.GetString(data, at + 1, Math.Min(data[at], data.Length - at - 1));
    }

    // ---- Writing ----

    private static byte[] Serialize(List<(int Sid, byte[] Data)> records)
    {
        using var output = new MemoryStream();
        foreach (var (sid, data) in records)
        {
            // BIFF8 records hold at most 8224 bytes; the rest goes in CONTINUE records.
            var first = Math.Min(data.Length, 8224);
            output.Write(Le16(sid));
            output.Write(Le16(first));
            output.Write(data, 0, first);
            for (var at = first; at < data.Length; at += 8224)
            {
                var length = Math.Min(8224, data.Length - at);
                output.Write(Le16(Continue));
                output.Write(Le16(length));
                output.Write(data, at, length);
            }
        }
        return output.ToArray();
    }

    // An 8-bit length, a flags byte and the characters: one byte each while they fit in Latin-1.
    private static byte[] ShortUnicode(string text)
    {
        var (flags, chars) = Characters(text);
        return [(byte)text.Length, flags, .. chars];
    }

    private static byte[] LongUnicode(string text)
    {
        var (flags, chars) = Characters(text);
        return [.. Le16(text.Length), flags, .. chars];
    }

    private static (byte Flags, byte[] Chars) Characters(string text) =>
        text.All(c => c < 256)
            ? ((byte)0, text.Select(c => (byte)c).ToArray())
            : ((byte)1, Encoding.Unicode.GetBytes(text));

    private static byte[] Le16(int value) => [(byte)value, (byte)(value >> 8)];

    private static byte[] Le32(int value) => [(byte)value, (byte)(value >> 8), (byte)(value >> 16), (byte)(value >> 24)];
}
